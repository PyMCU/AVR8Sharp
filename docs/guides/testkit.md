# Firmware testing with the TestKit

`Avr8Sharp.TestKit` turns the emulator into a fluent test harness: build a simulation,
attach probes, run it under a bound, and assert on the result.

## Building a simulation

Use a board preset for the fastest path:

```csharp
using Avr8Sharp.TestKit.Boards;

var uno = new ArduinoUnoSimulation();
uno.WithHex(File.ReadAllText("sketch.hex"));
```

`WithHex` and the other fluent methods return `AvrTestSimulation`, not the board type, so
keep the board in its own variable and call them on it. The board's properties (`PortB`,
`Serial`, `Adc` and so on) are not reachable from the value a fluent call returns.

Or build a custom simulation for chips not covered by a preset:

```csharp
using Avr8Sharp.TestKit;
using AVR8Sharp.Core.Peripherals;

var sim = AvrTestSimulation.Create(flashSize: 0x8000, sramBytes: 2048)
    .WithFrequency(16_000_000)
    .WithHex(File.ReadAllText("firmware.hex"))
    .AddGpio(GpioPort.PortBConfig, out var portB)
    .AddUsart(UsartPeripheral.Usart0Config, out var serial)
    .AddTimer(TimerPeripheral.Timer0Config);
```

## Running the simulation

| Method | When to use |
|---|---|
| `RunMilliseconds(ms)` | Fixed simulated time — simple cases where firmware is healthy |
| `RunMicroseconds(us)` | Fixed simulated time in microseconds, for pulses and short delays between stimuli |
| `RunCycles(n)` | Exact cycle count |
| `RunInstructions(n)` | Exact instruction count |
| `RunUntil(predicate)` | Stop as soon as a condition is true |
| `RunUntilMs(predicate, maxMs)` | Stop on condition, timeout in simulated time |
| `RunUntilSerial(probe, text)` | Stop when serial output contains a string |
| `RunToBreak()` | Stop at the next `BREAK` (0x9598) instruction |
| `RunToAddress(byteAddr)` | Stop when PC reaches a byte address (from objdump) |
| `RunToWordAddress(wordAddr)` | Stop when PC reaches a word address (`Cpu.Pc`) |

`RunUntil`, `RunToBreak` and the address helpers throw `TimeoutException` after
`maxInstructions` instructions (100,000 by default). `RunUntilMs` and `RunUntilSerial` throw
after `maxMs` of simulated time (1000 ms and 2000 ms by default).

`RunCycles` and `RunMilliseconds` stop at the first instruction boundary at or after the
target, so a run can end up to one instruction late.

## Strict mode for unmounted ports

By default, firmware that writes the registers of a GPIO port the simulation never mounted
writes plain memory, and the test sees nothing. Strict mode turns such an access into an
`UnmountedIoAccessException` that names the register and the address:

```csharp
var sim = AvrTestSimulation.Create()
    .WithStrict()
    .WithAsm("ldi r16, 0xFF\nout 0x04, r16\nbreak");   // DDRB, but port B is not mounted

sim.RunToBreak();   // throws UnmountedIoAccessException: DDRB (0x24) written ...
```

`UnmountedAccess = UnmountedAccessMode.Warn` records one message per register in
`sim.Warnings` and lets the run continue. The check covers the ATmega ports A to G. The
ATtiny presets do not check, since other peripherals share that address range there.

## Instruction counters

`EnableCounting()` counts, from the next run on, how many times each program word executed,
the cycles spent there and, for conditional branches and skips, how often they were taken.
Runs are about a third slower while counting is on.

```csharp
var counts = uno.EnableCounting();
uno.RunMilliseconds(100);

Console.WriteLine($"{counts.TotalInstructions} instructions, {counts.TotalCycles} cycles");
Console.WriteLine($"word 0x0034 ran {counts.PcCount[0x34]} times");
File.WriteAllText("counts.json", counts.ToJson());

uno.DisableCounting();
```

The arrays are indexed by word address, as `Cpu.Pc` is. `RunCyclesCounted(n)` and
`RunUntilCounted(predicate)` turn counting on, run, and return the counters. Interrupt entry
is not charged to any address, so `TotalCycles` can trail `Cpu.Cycles` by a few cycles per
interrupt.
## Serial probes

`AddUsart(config, out var serial)` returns a `SerialProbe` that captures all transmitted
bytes. The presets expose theirs as `Serial` (Uno) and `Serial0` to `Serial3` (Mega):

```csharp
var mega = new ArduinoMegaSimulation();
mega.WithHex(hex);

mega.RunUntilSerial(mega.Serial0, "Ready", maxMs: 2000);

mega.Serial0.Text.Should().Contain("Ready");
mega.Serial0.Lines.Should().HaveCount(3);
mega.Serial0.ByteCount.Should().BeGreaterThan(0);
```

## Assertions

### CPU health

```csharp
using Avr8Sharp.TestKit;

sim.Cpu.Should().HaveSreg(0x02);           // SREG equals 0x02 (only Z set)
sim.Cpu.Should().HaveZeroFlag();           // Z set, whatever the other flags
sim.Cpu.Should().HaveRegister(16, 0xFF);   // r16 == 0xFF
sim.Cpu.Should().HavePC(0x0042);           // PC at word address
```

### GPIO ports

```csharp
uno.PortB.Should().HavePinHigh(5);         // PB5 driven high by firmware
uno.PortB.Should().HavePinLow(0);
```

### Memory

```csharp
sim.Memory.Should().HaveBytesAt(0x0200, new byte[] { 0xDE, 0xAD, 0xBE, 0xEF });
```

### Serial

```csharp
uno.Serial.Should().Contain("Hello");
uno.Serial.Should().HaveLineCount(5);
```

## Inline assembly

Tests that target individual instructions can assemble code inline without an external
toolchain:

```csharp
var sim = AvrTestSimulation.Create()
    .WithAsm("ldi r16, 0x55\r\nneg r16\r\nbreak");

sim.RunToBreak();

sim.Cpu.Should().HaveRegister(16, 0xAB);
```

## Simulating external input

### GPIO (button, sensor output)

Drive a pin from outside the simulation to simulate a button press or an external signal:

```csharp
// Simulate pressing a button on PD2 (INT0, active-low)
uno.PortD.SetPinValue(2, false);   // pull low → button pressed
uno.RunMilliseconds(10);
uno.PortD.SetPinValue(2, true);    // release
uno.RunUntilSerial(uno.Serial, "clicked", maxMs: 500);
```

`SetPinValue` holds the pin at that level until `ReleasePin(2)` lets it float again; a
floating input reads its pull-up. For a short pulse, `RunMicroseconds` gives finer steps:

```csharp
uno.PortD.SetPinValue(2, true);
uno.RunMicroseconds(10);
uno.PortD.ReleasePin(2);
```

### UART RX (host → firmware)

Inject bytes into the firmware's receive buffer:

```csharp
// Send the string "hello\n" to the firmware over USART0
foreach (var b in System.Text.Encoding.ASCII.GetBytes("hello\n"))
{
    uno.Serial.InjectByte(b);
    uno.RunMilliseconds(2);   // let the frame arrive before sending the next
}

uno.RunUntilSerial(uno.Serial, "got: hello", maxMs: 1000);
```

A byte reaches the firmware one frame time after `InjectByte` (1.04 ms at 9600 baud).
`InjectByte` drops, without telling you, a byte sent while the previous one is still
arriving or while the firmware has not enabled the receiver, so run at least one frame time
between bytes and inject only after the firmware has called `Serial.begin`.

### ADC (analog sensor)

Set the voltage on an ADC channel, in volts, before or during the run. The firmware reads
it on the next ADC conversion. The Uno and Mega presets already have an ADC, `Adc`:

```csharp
var uno = new ArduinoUnoSimulation();
uno.WithHex(hex);

// 2.5 V on A0 → mid-scale (512 counts at 10-bit / 5 V reference)
uno.Adc.ChannelValues[0] = 2.5;

uno.RunUntilSerial(uno.Serial, "adc=512", maxMs: 1000);
```

You can change the value mid-run to simulate a changing sensor:

```csharp
uno.RunMilliseconds(100);
uno.Adc.ChannelValues[0] = 4.0;   // voltage rises
uno.RunUntilSerial(uno.Serial, "adc=819", maxMs: 1000);
```

### TWI / I²C (slave device simulation)

When the firmware is the master, the Uno and Mega presets answer it with `TwiBus`, a
scripted slave. It acknowledges the addresses you add, records what the firmware writes, and
answers reads from a queue (0xFF once the queue is empty). With no address added, every
address is NACKed, as on a bus with no device. For firmware that is the slave, see
[Peripherals](../peripherals/index.md).

```csharp
var uno = new ArduinoUnoSimulation();
uno.WithHex(hex);

// A temperature sensor at 0x48 that answers a read with two bytes
uno.TwiBus.Addresses.Add(0x48);
uno.TwiBus.Responses.Enqueue(0x19);   // 25 °C
uno.TwiBus.Responses.Enqueue(0x00);

uno.RunUntilSerial(uno.Serial, "temp=25", maxMs: 1000);
uno.TwiBus.Writes.Should().Equal(0x00);   // the firmware selected register 0
```

The response queue is shared by every address. For a device with behaviour of its own,
implement `ITwiEventHandler` and assign it to `uno.Twi.EventHandler`; it must call the
matching `Complete...` method of the `TwiPeripheral` for each event, as `TwiDeviceStub` does.
`SpiBus` does the same for SPI: it records every byte in `Mosi` and answers from `Responses`.

---

## Debugging a failing test

### Reading the TimeoutException message

When a bounded run times out, the exception says which limit was hit. `RunUntilSerial` and
`RunUntilMs` report the simulated time and the cycle counter:

```
System.TimeoutException: RunUntilMs: predicate was not satisfied within 2000 ms of simulated time (32000000 cycles elapsed).
```

The message does not include the CPU state. Read it from `uno.Cpu` in the test, or catch the
exception and print it:

- **`Cpu.Pc`** (word address): convert to byte address with `× 2` and cross-reference with
  `avr-objdump -d firmware.elf` to find which function the firmware was stuck in.
- **`Cpu.Sreg`**: 0x02 means only the Zero flag is set; the firmware may be in a tight
  busy-wait loop.
- **`Cpu.Sp`**: compare with RAMEND (`0x08FF` on Uno). If SP is near RAMEND the stack has not
  grown, suggesting the firmware never reached `main()` or its `setup()`.

A program counter that leaves flash raises `InvalidOperationException` with PC, the cycle
count, SREG and SP in the message.

### Step-by-step bisection

Run a small number of instructions at a time and print state at each checkpoint:

```csharp
var uno = new ArduinoUnoSimulation();
uno.WithHex(hex);

for (int i = 0; i < 100; i++)
{
    uno.RunInstructions(1000);
    Console.WriteLine(
        $"PC=0x{uno.Cpu.Pc:X4}  SP=0x{uno.Cpu.Sp:X4}  " +
        $"SREG=0x{uno.Cpu.Sreg:X2}  Serial=\"{uno.Serial.Text}\"");
}
```

### Checking CPU health mid-run

Assert after each segment to pinpoint when the firmware goes wrong:

```csharp
uno.RunMilliseconds(10);
uno.Cpu.Should().HaveInterruptsEnabled(because: "setup() should have run SEI");
uno.Cpu.Should().HaveSP(0x08F8, "stack should be shallow after setup");

uno.RunUntilSerial(uno.Serial, "ready", maxMs: 500);
uno.PortB.Should().HavePinHigh(5, "LED should be on after init");
```

### Verify the firmware actually loaded

If the PC never moves from 0, the HEX file may not have loaded correctly:

```csharp
uno.RunInstructions(10);
Assert.That(uno.Cpu.Pc, Is.GreaterThan(0u), "PC did not advance — HEX load failed?");
```

---

## Deterministic instruction count

Because the clock is driven by executed cycles (not wall-clock), the instruction count is
reproducible across machines. Use it as a compiler-size regression guard:

```csharp
var uno = new ArduinoUnoSimulation();
uno.WithHex(hex);

uno.RunUntilSerial(uno.Serial, "PASS");

// Fail the test if the firmware grew by more than 10 %
Assert.That(uno.Cpu.Cycles, Is.LessThanOrEqualTo(expectedCycles * 1.10));
```
