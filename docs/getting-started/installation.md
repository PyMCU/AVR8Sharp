# Installation

Avr8Sharp targets **.NET 10**. You need the .NET 10 SDK installed.

## From NuGet

```bash
dotnet add package Avr8Sharp --prerelease              # the emulator core
dotnet add package Avr8Sharp.TestKit --prerelease      # fluent harness for firmware tests (optional)
```

```{note}
These pages describe the code that will be released as `2.0.0-beta1`, which is not on NuGet
yet. The latest published release is `1.1.0`, where several types still carry the `Avr`
prefix (`AvrIoPort` for `GpioPort`, `AvrUsart` for `UsartPeripheral` and so on; the
changelog lists them all). Once `2.0.0-beta1` is published, pass `--prerelease` (or set
`<Version>*-*</Version>` in your `.csproj`) to get it.
```

| Package | Purpose |
|---|---|
| [`Avr8Sharp`](https://www.nuget.org/packages/Avr8Sharp) | CPU, peripherals, instruction decoders. AOT-compatible, trimmable. |
| [`Avr8Sharp.TestKit.Core`](https://www.nuget.org/packages/Avr8Sharp.TestKit.Core) | `AvrTestSimulation`, board presets and probes, without FluentAssertions. |
| [`Avr8Sharp.TestKit`](https://www.nuget.org/packages/Avr8Sharp.TestKit) | TestKit.Core plus the FluentAssertions-based `.Should()` checks. |

## From source

```bash
git clone https://github.com/PyMCU/avr8sharp.git
cd avr8sharp
dotnet build
dotnet test
```
