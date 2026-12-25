# Avr8Sharp.TestKit — Design Notes

## Files Created
```
src/Avr8Sharp.TestKit/
├── Avr8Sharp.TestKit.csproj          # FluentAssertions 6.12.0 + Core ref
├── AvrTestSimulation.cs              # Fluent builder + execution engine
├── MemoryView.cs                  # Read-only SRAM wrapper for assertions
├── Probes/
│   └── SerialProbe.cs               # Captures USART TX bytes
├── Assertions/
│   ├── CpuAssertions.cs          # HaveRegister, HavePC, HaveSP, SREG flags
│   ├── SerialProbeAssertions.cs     # Contain, StartWith, ContainLine, etc.
│   ├── GpioAssertions.cs         # HavePinHigh, HavePinLow, HaveOutputValue
│   └── MemoryAssertions.cs       # HaveByteAt, HaveWordAt, HaveBytesAt
└── Extensions/
    └── AssertionExtensions.cs       # .Should() for AvrCpu, SerialProbe, GpioPort, MemoryView
```

## AvrTestSimulation API

### Configuration (builder methods, all return `this`)
- `.Create(flashSize, sramBytes)` — static factory (default: 0x8000, 8192)
- `.WithFrequency(uint hz)` — default 16 MHz
- `.LoadHex(string)` — Intel HEX (gcc/avra output)
- `.LoadAsm(string)` — inline assembly via AvrAssembler
- `.LoadBytes(byte[])` — raw binary
- `.AddGpio(GpioPortConfig, out GpioPort)`
- `.AddUsart(UsartConfig, out SerialProbe)` — auto-captures TX
- `.AddUsart(UsartConfig)` — no capture
- `.AddTimer(TimerConfig)` / `.AddTimer(config, out TimerPeripheral)`
- `.AddSpi(SpiConfig, out SpiPeripheral)`
- `.AddTwi(TwiConfig, out TwiPeripheral)`
- `.AddAdc(AdcConfig, out AdcPeripheral)`

### Execution (all return `this`)
- `.RunCycles(long)` — precise cycle count
- `.RunMilliseconds(double)` — simulated time
- `.RunInstructions(int)` — instruction count
- `.RunUntil(Func<AvrTestSimulation,bool>, maxInstructions=100_000)`
- `.RunToBreak(maxInstructions=100_000)` — stops AT BREAK (0x9598), not executing it
- `.RunToAddress(int byteAddress, maxInstructions=100_000)`

## Assertion Classes

### CpuAssertions (`cpu.Should()`)
- `.HaveRegister(index, byte)` — R0–R31
- `.HavePC(uint)` — word address
- `.HaveSP(ushort)`
- `.HaveCycles(int)`
- `.HaveSreg(byte)` — raw SREG byte
- `.HaveCarryFlag(bool=true)` / `.HaveZeroFlag` / `.HaveNegativeFlag` / `.HaveOverflowFlag` / `.HaveHalfCarryFlag` / `.HaveInterruptsEnabled`

### SerialProbeAssertions (`serial.Should()`)
- `.Contain(string)` / `.NotContain` / `.StartWith` / `.EndWith` / `.Be`
- `.BeEmpty()`
- `.HaveLineCount(int)` / `.ContainLine(string)`

### GpioAssertions (`portB.Should()`)
- `.HavePinHigh(int)` / `.HavePinLow(int)` / `.HavePinInput(int)` / `.HavePinInputPullup(int)`
- `.HavePinState(int, PinState)`
- `.HaveOutputValue(byte)` — bitmask of all 8 output pins

### MemoryAssertions (`sim.Memory.Should()`)
- `.HaveByteAt(address, byte)` / `.HaveWordAt(address, ushort)` / `.HaveWordBEAt` / `.HaveBytesAt(address, byte[])`

## SerialProbe
- `probe.Text` — all captured output as string
- `probe.Lines` — split on '\n', '\r' trimmed
- `probe.Clear()` — reset buffer
- `probe.InjectByte(byte)` — simulate incoming RX byte (calls `UsartPeripheral.WriteByte`)
