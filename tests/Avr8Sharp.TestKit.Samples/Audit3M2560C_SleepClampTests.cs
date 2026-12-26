using Avr8Sharp.TestKit.Boards;
using static Avr8Sharp.TestKit.Samples.Audit3M2560C_PortOverrideTests;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q), 13.2.5 Digital Input Enable and Sleep Modes: "The signal denoted SLEEP in the figure, is set by
/// the MCU Sleep Controller in Power-down mode, Power-save mode, and Standby mode ... SLEEP is also overridden by
/// various other alternate functions", with DIEOE = PCINTn • PCIEx, DIEOV = 1 on the pin change pins (Tables 13-7, 13-8,
/// 13-17, 13-28, 13-29, 13-31, 13-32) and DIEOE = INTn ENABLE, DIEOV = 1 on the external interrupt pins (Tables 13-14,
/// 13-16). The edges of the fix in 215ad30: each sleep mode, PCIE on and off, DIDR2, the wake-up.
/// </summary>
[TestFixture]
public class Audit3M2560C_SleepClampTests
{
    private const int Idle = 0x01, AdcNoise = 0x03, PowerDown = 0x05, PowerSave = 0x07, Standby = 0x0D, ExtStandby = 0x0F;

    // Sleeps with PCMSK set and PCIEx clear, INT0 (low level on PD0) the wake-up; r20 = PCIFR after the sleep
    private static int FlagAfterSleep(char port, int pin, int pcmsk, int bit, int smcr, bool startHigh, Action<ArduinoMegaSimulation> duringSleep)
    {
        var m = new ArduinoMegaSimulation();
        Port(m, port).SetPinValue((byte)pin, startHigh);
        m.PortD.SetPinValue(0, true);
        m.WithAsm($@"
            jmp main
            .org 0x04
            clr r17
            out 0x1D, r17
            reti
            .org 0x200
        main:
            ldi r16, {bit}
            sts {pcmsk}, r16
            ldi r16, 0x07
            out 0x1B, r16
            ldi r16, 0x01
            out 0x1D, r16
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
            in r20, 0x1B
            break
        ");
        m.RunCycles(200);
        Assert.That(m.Cpu.IsSleeping, Is.True, "asleep");
        duringSleep(m);
        Assert.That(m.Cpu.IsSleeping, Is.True, "still asleep: PCIEx is clear");
        m.PortD.SetPinValue(0, false);
        m.RunToBreak();
        return m.Data[20];
    }

    private static void Pulse(ArduinoMegaSimulation m, char port, int pin)
    {
        Port(m, port).SetPinValue((byte)pin, true);
        m.RunCycles(10);
        Port(m, port).SetPinValue((byte)pin, false);
        m.RunCycles(10);
    }

    [TestCase('B', 0, 0x6B, 0x01, 0, Idle, 1, Description = "13.2.5: no clamp in idle: a pulse on PB0 with PCIE0 clear sets PCIF0")]
    [TestCase('B', 0, 0x6B, 0x01, 0, AdcNoise, 1, Description = "13.2.5: no clamp in ADC noise reduction: the pulse sets PCIF0")]
    [TestCase('B', 0, 0x6B, 0x01, 0, PowerDown, 0, Description = "13.2.5: clamped in power-down: the pulse sets no PCIF0")]
    [TestCase('B', 0, 0x6B, 0x01, 0, PowerSave, 0, Description = "13.2.5: clamped in power-save")]
    [TestCase('B', 0, 0x6B, 0x01, 0, Standby, 0, Description = "13.2.5: clamped in standby")]
    [TestCase('B', 0, 0x6B, 0x01, 0, ExtStandby, 0, Description = "11.7 (\"identical to Power-save mode\") and 11.9.6 (clkI/O and clkADC stopped): clamped in extended standby too, against the list of 13.2.5")]
    [TestCase('E', 0, 0x6C, 0x01, 1, PowerDown, 0, Description = "Table 13-17 PE0: DIEOE = PCINT8 • PCIE1: clamped in power-down with PCIE1 clear")]
    [TestCase('E', 0, 0x6C, 0x01, 1, Idle, 1, Description = "Table 13-17 PE0: not clamped in idle")]
    [TestCase('J', 3, 0x6C, 0x10, 1, PowerSave, 0, Description = "Table 13-29 PJ3: DIEOE = PCINT12 • PCIE1: clamped in power-save with PCIE1 clear")]
    [TestCase('J', 6, 0x6C, 0x80, 1, Standby, 0, Description = "Table 13-28 PJ6: DIEOE = PCINT15 • PCIE1: clamped in standby with PCIE1 clear")]
    [TestCase('J', 6, 0x6C, 0x80, 1, AdcNoise, 1, Description = "Table 13-28 PJ6: not clamped in ADC noise reduction")]
    [TestCase('K', 5, 0x6D, 0x20, 2, PowerDown, 0, Description = "Table 13-31 PK5: DIEOE = PCINT21 • PCIE2: clamped in power-down with PCIE2 clear")]
    [TestCase('K', 5, 0x6D, 0x20, 2, Idle, 1, Description = "Table 13-31 PK5: not clamped in idle")]
    public void PulseWithPcieClear(char port, int pin, int pcmsk, int bit, int pcie, int smcr, int expected)
    {
        var flags = FlagAfterSleep(port, pin, pcmsk, bit, smcr, false, m => Pulse(m, port, pin));
        Assert.That((flags >> pcie) & 1, Is.EqualTo(expected));
    }

    [TestCase('B', 0, 0x6B, 0x01, 0, PowerDown, true, false, Description = "The clamp falls on a pin high as power-down begins: PCIF0 when the sleep ends (docs/compat/index.md)")]
    [TestCase('K', 0, 0x6D, 0x01, 2, Standby, false, true, Description = "A pin that rose under the clamp is high as standby ends: PCIF2 when the clamp lifts")]
    [TestCase('J', 0, 0x6C, 0x02, 1, PowerSave, false, false, Description = "A pin low through power-save: no PCIF1")]
    public void ClampEdgesOnWaking(char port, int pin, int pcmsk, int bit, int pcie, int smcr, bool startHigh, bool endHigh)
    {
        var flags = FlagAfterSleep(port, pin, pcmsk, bit, smcr, startHigh, m => {
            Port(m, port).SetPinValue((byte)pin, endHigh);
            m.RunCycles(10);
        });
        Assert.That((flags >> pcie) & 1, Is.EqualTo(startHigh || endHigh ? 1 : 0));
    }

    // PCIEx set: DIEOE = PCINTn • PCIEx keeps the input, the pin change wakes the CPU and its vector runs
    [TestCase('B', 0, 0x6B, 0x01, 0, 0x24, PowerDown)]
    [TestCase('B', 7, 0x6B, 0x80, 0, 0x24, PowerSave)]
    [TestCase('B', 3, 0x6B, 0x08, 0, 0x24, Standby)]
    [TestCase('B', 3, 0x6B, 0x08, 0, 0x24, ExtStandby)]
    [TestCase('B', 3, 0x6B, 0x08, 0, 0x24, Idle)]
    [TestCase('B', 3, 0x6B, 0x08, 0, 0x24, AdcNoise)]
    [TestCase('E', 0, 0x6C, 0x01, 1, 0x28, PowerDown)]
    [TestCase('J', 0, 0x6C, 0x02, 1, 0x28, PowerDown)]
    [TestCase('J', 6, 0x6C, 0x80, 1, 0x28, Standby)]
    [TestCase('K', 0, 0x6D, 0x01, 2, 0x2C, PowerDown)]
    [TestCase('K', 7, 0x6D, 0x80, 2, 0x2C, PowerSave)]
    public void PinChangeWakes(char port, int pin, int pcmsk, int bit, int pcie, int vector, int smcr)
    {
        var m = new ArduinoMegaSimulation();
        Port(m, port).SetPinValue((byte)pin, false);
        m.WithAsm($@"
            jmp main
            .org {vector}
            ldi r21, 0x5A
            reti
            .org 0x200
        main:
            ldi r16, {bit}
            sts {pcmsk}, r16
            ldi r16, 0x07
            out 0x1B, r16
            ldi r16, {1 << pcie}
            sts 0x68, r16
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
            break
        ");
        m.RunCycles(200);
        Assert.That(m.Cpu.IsSleeping, Is.True, "asleep");
        Port(m, port).SetPinValue((byte)pin, true);
        m.RunToBreak();
        Assert.That(m.Data[21], Is.EqualTo(0x5A));
    }

    [Test(Description = "Tables 13-31/13-32 PK: DIEOE = PCINTn • PCIE2, DIEOV 1 overrides DIDR2: with PCIE2 clear a DIDR2 pin reads 0 and sets no PCIF2; with PCIE2 set it reads and sets PCIF2")]
    public void Didr2AndPinChange()
    {
        var m = new ArduinoMegaSimulation();
        m.PortK.SetPinValue(0, false);
        Write(m, "0x7D=01 0x6D=01 0x3B=07");
        m.PortK.SetPinValue(0, true);
        m.RunCycles(4);
        Assert.That(m.Cpu.ReadData(0x106) & 1, Is.Zero, "PINK0 with DIDR2");
        Assert.That(m.Data[0x3B], Is.Zero, "no PCIF2");
        Write(m, "0x68=04");
        Assert.That(m.Cpu.ReadData(0x106) & 1, Is.EqualTo(1), "PINK0 with PCIE2");
        Assert.That(m.Data[0x3B] & 0x04, Is.EqualTo(0x04), "the input coming back is a change");
    }

    // DIEOE = INTn ENABLE: an enabled asynchronous INT3:0 sees an edge in power-down; a masked one is clamped
    [TestCase(0, 0x03, 0x04)]
    [TestCase(1, 0x0C, 0x08)]
    [TestCase(2, 0x30, 0x0C)]
    [TestCase(3, 0xC0, 0x10)]
    public void EnabledInt3To0EdgeWakesFromPowerDown(int n, int rising, int vector)
    {
        var m = new ArduinoMegaSimulation();
        m.PortD.SetPinValue((byte)n, false);
        m.WithAsm($@"
            jmp main
            .org {vector}
            ldi r21, 0x5A
            reti
            .org 0x200
        main:
            ldi r16, {rising}
            sts 0x69, r16
            ldi r16, 0xFF
            out 0x1C, r16
            ldi r16, {1 << n}
            out 0x1D, r16
            ldi r16, {PowerDown}
            out 0x33, r16
            sei
            sleep
            break
        ");
        m.RunCycles(200);
        Assert.That(m.Cpu.IsSleeping, Is.True);
        m.PortD.SetPinValue((byte)n, true);
        m.RunToBreak();
        Assert.That(m.Data[21], Is.EqualTo(0x5A));
    }

    [TestCase(0, PowerDown, 0)]
    [TestCase(3, PowerDown, 0)]
    [TestCase(2, Standby, 0)]
    [TestCase(1, Idle, 1)]
    public void MaskedInt3To0PulseInSleep(int n, int smcr, int expected)
    {
        // Wakes on PCINT0 (PB0, PCIE0 set); the INTn pin, masked and rising-edge, gets a pulse during the sleep
        var m = new ArduinoMegaSimulation();
        m.PortB.SetPinValue(0, false);
        m.PortD.SetPinValue((byte)n, false);
        m.WithAsm($@"
            jmp main
            .org 0x24
            reti
            .org 0x200
        main:
            ldi r16, 0xFF
            sts 0x69, r16
            out 0x1C, r16
            ldi r16, 0x01
            sts 0x6B, r16
            sts 0x68, r16
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
            in r20, 0x1C
            break
        ");
        m.RunCycles(200);
        Assert.That(m.Cpu.IsSleeping, Is.True);
        Pulse(m, 'D', n);
        Assert.That(m.Cpu.IsSleeping, Is.True);
        m.PortB.SetPinValue(0, true);
        m.RunToBreak();
        Assert.That((m.Data[20] >> n) & 1, Is.EqualTo(expected));
    }

    // INT7:4 need the I/O clock for edges; DIEOE = INTn ENABLE keeps the input for a level
    [TestCase(4, 0x14)]
    [TestCase(5, 0x18)]
    [TestCase(6, 0x1C)]
    [TestCase(7, 0x20)]
    public void EnabledInt7To4LevelWakesFromPowerDown(int n, int vector)
    {
        var m = new ArduinoMegaSimulation();
        m.PortE.SetPinValue((byte)n, true);
        m.WithAsm($@"
            jmp main
            .org {vector}
            clr r17
            out 0x1D, r17
            ldi r21, 0x5A
            reti
            .org 0x200
        main:
            ldi r16, {1 << n}
            out 0x1D, r16
            ldi r16, {PowerDown}
            out 0x33, r16
            sei
            sleep
            break
        ");
        m.RunCycles(200);
        Assert.That(m.Cpu.IsSleeping, Is.True);
        m.PortE.SetPinValue((byte)n, false);
        m.RunToBreak();
        Assert.That(m.Data[21], Is.EqualTo(0x5A));
    }
}
