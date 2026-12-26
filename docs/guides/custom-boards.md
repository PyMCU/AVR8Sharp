# Custom board configurations

The board presets (`ArduinoUnoSimulation`, etc.) cover the most common cases, but any
AVR 8-bit device can be modelled because all peripheral register addresses are fully
configurable.

## Using AvrTestSimulation directly

```csharp
using Avr8Sharp.TestKit;
using AVR8Sharp.Core.Peripherals;

var sim = AvrTestSimulation.Create(flashSize: 0x4000, sramBytes: 1024)
    .WithFrequency(8_000_000)
    .WithHex(hex)
    .AddGpio(portConfig, out var portB)
    .AddTimer(timerConfig, out var timer0)
    .AddUsart(usartConfig, out var serial);
```

Call `WithFrequency` before the `Add...` calls: USART, SPI, TWI and EEPROM read the frequency
when they are created. With `AddClock` (CLKPR) added first, the run times, the EEPROM write
time and the watchdog follow `WithFrequency` and the firmware's CLKPR writes from then on; see
[Sleep, clocks and power](../peripherals/power.md#clock-prescaler). Asynchronous Timer2 takes
the CPU clock in its `ClockFrequency`, which a board that does not run at 16 MHz sets.

Set `sim.Cpu.RamStart` to the chip's first SRAM address (0x60 on the ATtiny parts, 0x100 on
the ATmega328P, 0x200 on the ATmega2560): `Cpu.Reset()` returns the I/O space below it to
its reset values. `sim.Cpu.StackLowLimit` makes a stack that grows below that address throw
`AvrStackOverflowException` instead of overwriting the I/O registers.

On an ATtiny, also set `sim.Cpu.SleepConfig` to `SleepConfig.McucrTiny` (`McucrTinyX4` on the
ATtiny24/44/84), since the default is the megas' SMCR, and set `sim.Cpu.OscillatorStartUpCycles`
to the wake-up time from power-down that the clock fuses select.

## Peripheral configs

Each peripheral takes a config object that maps it to the registers of your target chip.
Addresses are data-space addresses (I/O address + 0x20). Interrupt vectors are word
addresses: vector number × 2 on parts with two-word vector entries, such as the ATmega328P.
The examples below repeat the ATmega328P values that the library ships, so they can be
checked against the datasheet.

### GPIO port

```csharp
var portConfig = new GpioPortConfig(
    pin: 0x23, ddr: 0x24, port: 0x25,
    pinChange: new PinChangeInterrupt(
        pcie: 0, pcicr: 0x68, pcifr: 0x3B, pcmsk: 0x6B,
        pinChangeInterrupt: 6, mask: 0xFF, offset: 0),
    externalInterrupts: []);
```

This is `GpioPort.PortBConfig`. External interrupts are listed per pin index (`null` for a
pin without one); see `GpioPort.PortDConfig` for INT0 and INT1.

### Timer

Timers are configured with `TimerConfig`, which takes the register addresses, interrupt
vectors (as word addresses), comparator pins, and prescaler table. To change a few values of
an existing config, `CreateNew` copies it; this is how the ATmega2560 configs are built:

```csharp
// The vectors of Mega2560Timer0Config; the shipped one also moves the compare pins
var timerConfig = TimerPeripheral.Timer0Config.CreateNew(
    comparatorAInterrupt: 0x2A,
    comparatorBInterrupt: 0x2C,
    overflowInterrupt: 0x2E);
```

The ATtiny85 TC1 is a different timer (one `TCCR1`, OCR1C as TOP, prescalers up to /16384),
so it has its own peripheral, `AttinyTimer1Peripheral`, configured with `AttinyTimer1Config`:
see `ATtiny85Simulation`.

### USART

```csharp
var usartConfig = new UsartConfig
{
    RxCompleteInterrupt = 0x24,
    DataRegisterEmptyInterrupt = 0x26,
    TxCompleteInterrupt = 0x28,
    UDR = 0xC6, UCSRA = 0xC0, UCSRB = 0xC1, UCSRC = 0xC2,
    UBRRL = 0xC4, UBRRH = 0xC5,
};
```

This is `UsartPeripheral.Usart0Config`. A USART whose UCSRC shares its address with UBRRH
(the URSEL bit of older ATmega parts) cannot be described.

### EEPROM

```csharp
var eepromConfig = new EepromConfig(
    eepromReadyInterrupt: 0x2C,   // word address of EE_RDY vector
    eecr: 0x3F, eedr: 0x40, eearl: 0x41, eearh: 0x42,
    eraseCycles: 28800, writeCycles: 28800, atomicCycles: 54400);

sim.AddEeprom(eepromConfig, eepromSize: 1024);
```

The cycle counts are at 16 MHz (1.8 ms and 3.4 ms); the peripheral scales them to the
simulation's frequency.

## Creating a reusable preset

Subclass `AvrTestSimulation` to create a reusable board class. The ATmega168 has the
ATmega328P's registers and vectors with half the memory, so the shipped configs fit it:

```csharp
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Probes;
using AVR8Sharp.Core.Peripherals;

public sealed class ATmega168Simulation : AvrTestSimulation
{
    private const int Flash = 0x4000;   // 16 KB
    private const int Sram  = 1024;

    public GpioPort PortB { get; }
    public GpioPort PortD { get; }
    public SerialProbe Serial { get; }

    public ATmega168Simulation() : base(Flash, Sram)
    {
        WithFrequency(16_000_000);
        Cpu.RamStart = 0x100;
        Cpu.StackLowLimit = 0x100;
        AddGpio(GpioPort.PortBConfig, out var b); PortB = b;
        AddGpio(GpioPort.PortDConfig, out var d); PortD = d;
        AddUsart(UsartPeripheral.Usart0Config, out var serial); Serial = serial;
        AddTimer(TimerPeripheral.Timer0Config);
    }
}
```

A chip with other register addresses needs its own configs, built as above.
