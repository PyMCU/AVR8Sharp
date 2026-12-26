using Avr8Sharp.TestKit.Boards;
using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapter 13 and Table 10-1 on the Uno (low fuse 0xFF: crystal, CKSEL0 1, SUT 11, "16K CK"
/// from power-down and power-save in Table 9-4): an edge on INT0, INT1 or a PCINT pin, or a low level on INT0 or INT1,
/// made by a host in each of the six sleep modes, undated (between two instructions, so at Cpu.Cycles), dated at
/// Cpu.Cycles and dated ahead. The three must wake the part on the same cycle, and the vector's first instruction
/// starts after the flag's own delay, the start-up time (none from idle and ADC noise reduction, "six clock cycles"
/// from standby and extended standby, 16K CK from power-down and power-save), the "four cycles in addition to the
/// start-up time" of 10.1 and the four-cycle response of 7.7.1.
/// </summary>
public static class Mega328HostEdgeSleep
{
    public static readonly (string Name, int Smcr, int StartUp)[] Modes = [
        ("idle", 0x01, 0), ("adc-noise-reduction", 0x03, 0), ("power-down", 0x05, 16384),
        ("power-save", 0x07, 16384), ("standby", 0x0D, 6), ("extended-standby", 0x0F, 6),
    ];

    // source: INT0/INT1 with a sense (falling, rising, change-fall, change-rise, low) or PCINT on port B, C, D
    public static (ArduinoUnoSimulation Uno, GpioPort Port, byte Pin, bool Level, uint BreakPc, int FlagDelay)
        Asleep(string source, string mode)
    {
        var uno = new ArduinoUnoSimulation();
        var smcr = Modes.Single(m => m.Name == mode).Smcr;
        var parts = source.Split(':');
        GpioPort port; byte pin; bool before; string setup; uint vector; int flagDelay = 0;
        switch (parts[0]) {
            case "INT0" or "INT1":
                var n = parts[0] == "INT0" ? 0 : 1;
                port = uno.PortD; pin = (byte)(2 + n); vector = (uint)(2 + 2 * n);
                var isc = parts[1] switch { "low" => 0, "change-fall" or "change-rise" => 1, "falling" => 2, _ => 3 };
                before = parts[1] is not ("rising" or "change-rise");
                setup = $"ldi r16, 0x{isc << (2 * n):X2}\nsts 0x69, r16\nldi r16, 0x{1 << n:X2}\nout 0x1D, r16";
                break;
            default:
                var (p, msk, pcie) = parts[1] switch { "B" => (uno.PortB, 0x6B, 0), "C" => (uno.PortC, 0x6C, 1), _ => (uno.PortD, 0x6D, 2) };
                port = p; pin = (byte)(parts[1] == "D" ? 4 : 0); vector = (uint)(6 + 2 * pcie); before = true;
                // Figure 13-1: PCIF two clocks after pin_sync, which follows the pin by one
                flagDelay = 3;
                setup = $"ldi r16, 0x{1 << pin:X2}\nsts 0x{msk:X2}, r16\nldi r16, 0x{1 << pcie:X2}\nsts 0x68, r16";
                break;
        }
        port.SetPinValue(pin, before);
        uno.WithAsm($@"
            jmp main
            .org 0x04
            ldi r23, 1
            break
            .org 0x08
            ldi r23, 2
            break
            .org 0x0C
            ldi r23, 3
            break
            .org 0x10
            ldi r23, 4
            break
            .org 0x14
            ldi r23, 5
            break
            .org 0x100
        main:
            {setup}
            ldi r16, 0x{smcr:X2}
            out 0x33, r16
            sei
            sleep
            ldi r24, 1
            break");
        uno.RunCycles(100);
        Assert.That(uno.Cpu.IsSleeping, Is.True, $"asleep in {mode}");
        return (uno, port, pin, !before, vector + 1, flagDelay);
    }

    // Makes the change in the way given at cycle t and returns (the BREAK's word address, cycles from t to the BREAK
    // after the vector's one-cycle LDI, what the main line did)
    public static (uint Pc, ulong Cycles, byte Main) Run(string source, string mode, string how, out ulong expected, out uint breakPc)
    {
        var (uno, port, pin, level, pc, flagDelay) = Asleep(source, mode);
        breakPc = pc;
        expected = (ulong)(flagDelay + Modes.Single(m => m.Name == mode).StartUp + 4 + 4 + 1);
        ulong t;
        switch (how) {
            case "undated": t = uno.Cpu.Cycles; port.SetPinValue(pin, level); break;
            case "dated-now": t = uno.Cpu.Cycles; port.SetPinValue(pin, level, t); break;
            default: t = uno.Cpu.Cycles + 5; port.SetPinValue(pin, level, t); break;
        }
        uno.RunToBreak(100_000);
        return (uno.Cpu.Pc, uno.Cpu.Cycles - t, uno.Data[24]);
    }
}

[TestFixture]
public class Mega328Audit5InterruptHostEdgeSleepTests
{
    private static readonly string[] Modes = ["idle", "adc-noise-reduction", "power-down", "power-save", "standby", "extended-standby"];

    public static IEnumerable<TestCaseData> PinChangeCases() =>
        from port in new[] { "B", "C", "D" }
        from mode in Modes
        from how in new[] { "undated", "dated-now", "dated-ahead" }
        select new TestCaseData($"PCINT:{port}", mode, how);

    [TestCaseSource(nameof(PinChangeCases))]
    [Description("13: \"Pin change interrupts on PCINT23...0 are detected asynchronously. This implies that these interrupts can be used for waking the part also from sleep modes other than Idle mode\" (Table 10-1: pin change wakes from all six), Figure 13-1, 10.1 \"halted for four cycles in addition to the start-up time\" and 7.7.1: a pin change made by the host, undated or dated, wakes the part and its vector starts at t + 3 + start-up + 8")]
    public void HostPinChangeWakesOnTheCycleOfItsDate(string source, string mode, string how)
    {
        var (pc, cycles, main) = Mega328HostEdgeSleep.Run(source, mode, how, out var expected, out var breakPc);
        Assert.That((pc, cycles, main), Is.EqualTo((breakPc, expected, (byte)0)), "(the vector's BREAK, cycles from the change to it, the main line not yet run)");
    }

    public static IEnumerable<TestCaseData> ExternalDatedAheadCases() =>
        from n in new[] { "INT0", "INT1" }
        from sense in new[] { "falling", "rising", "change-fall", "change-rise", "low" }
        from mode in Modes
        where !(sense == "low" && mode == "power-down")
        select new TestCaseData($"{n}:{sense}", mode, "dated-ahead");

    [TestCaseSource(nameof(ExternalDatedAheadCases))]
    [Description("13: \"Low level interrupts and the edge interrupt on INT2:0 are detected asynchronously. This implies that these interrupts can be used for waking the part also from sleep modes other than Idle mode\" (revision B item 4), Tables 13-1 and 13-2, Table 10-1 (INT1, INT0 wake from all six), 10.1 and 7.7.1: an edge or a low level on INT0 or INT1 dated by the host wakes the part and its vector starts at t + start-up + 8")]
    public void DatedExternalInterruptWakesOnItsCycle(string source, string mode, string how)
    {
        var (pc, cycles, main) = Mega328HostEdgeSleep.Run(source, mode, how, out var expected, out var breakPc);
        Assert.That((pc, cycles, main), Is.EqualTo((breakPc, expected, (byte)0)), "(the vector's BREAK, cycles from the edge to it, the main line not yet run)");
    }
}
