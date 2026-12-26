using Avr8Sharp.TestKit.Boards;
using static Avr8Sharp.TestKit.Samples.Audit3M2560C_PortOverrideTests;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q), 13.2.5 Digital Input Enable and Sleep Modes on the Mega preset, fourth audit: the masked
/// asynchronous INT3:0 pins in "Interrupt on Any Logic Change" mode, and the edges of the fixes 5570e42 (one clamp per
/// pin), 496daed (DIDR yields to the row's terms) and 9aafaf4 (extended standby clamps too).
/// </summary>
[TestFixture]
public class Audit4M2560C_SleepClampTests
{
    private const int Idle = 0x01, AdcNoise = 0x03, PowerDown = 0x05, PowerSave = 0x07, Standby = 0x0D, ExtStandby = 0x0F;

    // INTn masked with EICRA = eicra; PB0's pin change (PCIE0 set) wakes the CPU; r20 = EIFR after the sleep
    private static int EifrAfterSleep(int n, int eicra, int smcr, bool high, bool pulse)
    {
        var m = new ArduinoMegaSimulation();
        m.PortB.SetPinValue(0, false);
        m.PortD.SetPinValue((byte)n, high);
        m.WithAsm($@"
            jmp main
            .org 0x24
            reti
            .org 0x200
        main:
            ldi r16, {eicra}
            sts 0x69, r16
            ldi r16, 0xFF
            out 0x1C, r16
            ldi r16, 0x01
            sts 0x6B, r16
            out 0x1B, r16
            sts 0x68, r16
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
            in r20, 0x1C
            break
        ");
        m.RunCycles(200);
        Assert.That(m.Cpu.IsSleeping, Is.True, "asleep");
        if (pulse) {
            m.PortD.SetPinValue((byte)n, true);
            m.RunCycles(10);
            m.PortD.SetPinValue((byte)n, false);
            m.RunCycles(10);
        }
        Assert.That(m.Cpu.IsSleeping, Is.True, "still asleep: INTn is masked");
        m.PortB.SetPinValue(0, true);
        m.RunToBreak();
        return (m.Data[20] >> n) & 1;
    }

    [TestCase(0, 0x01, PowerDown, 1, Description = "13.2.5: \"If a logic high level is present on an asynchronous external interrupt pin configured as 'Interrupt on Any Logic Change on Pin' while the external interrupt is not enabled, the corresponding External Interrupt Flag will be set when resuming from the above mentioned Sleep mode\": INT0, power-down")]
    [TestCase(2, 0x10, Standby, 1, Description = "13.2.5, the same sentence: INT2, standby")]
    [TestCase(3, 0x40, PowerSave, 1, Description = "13.2.5, the same sentence: INT3, power-save")]
    [TestCase(1, 0x04, ExtStandby, 1, Description = "13.2.5 with 11.7 (extended standby identical to power-save): INT1, extended standby")]
    [TestCase(0, 0x01, Idle, 0, Description = "13.2.5: no clamp in idle, so a steady high level on a masked any-change INT0 makes no change and no flag")]
    [TestCase(0, 0x01, AdcNoise, 0, Description = "13.2.5: no clamp in ADC noise reduction: no flag")]
    public void HighOnMaskedAnyChangePinSetsFlagOnResuming(int n, int eicra, int smcr, int expected)
    {
        Assert.That(EifrAfterSleep(n, eicra, smcr, true, false), Is.EqualTo(expected));
    }

    [TestCase(0, 0x03, ExtStandby, 0, Description = "9aafaf4: extended standby clamps a masked INT0 (rising edge): a pulse sets no INTF0")]
    [TestCase(2, 0x30, ExtStandby, 0, Description = "9aafaf4: the same on INT2")]
    [TestCase(0, 0x03, AdcNoise, 1, Description = "13.2.5: ADC noise reduction does not clamp: the pulse on a masked INT0 sets INTF0")]
    public void PulseOnMaskedRisingPin(int n, int eicra, int smcr, int expected)
    {
        Assert.That(EifrAfterSleep(n, eicra, smcr, false, true), Is.EqualTo(expected));
    }

    [Test(Description = "Table 13-14 PD0: DIEOE = INT0 ENABLE, DIEOV = 1 overrides the clamp of extended standby: an enabled INT0 rising edge wakes the CPU and its vector runs")]
    public void EnabledInt0EdgeWakesFromExtendedStandby()
    {
        var m = new ArduinoMegaSimulation();
        m.PortD.SetPinValue(0, false);
        m.WithAsm($@"
            jmp main
            .org 0x04
            ldi r21, 0x5A
            reti
            .org 0x200
        main:
            ldi r16, 0x03
            sts 0x69, r16
            ldi r16, 0xFF
            out 0x1C, r16
            ldi r16, 0x01
            out 0x1D, r16
            ldi r16, {ExtStandby}
            out 0x33, r16
            sei
            sleep
            break
        ");
        m.RunCycles(200);
        Assert.That(m.Cpu.IsSleeping, Is.True);
        m.PortD.SetPinValue(0, true);
        m.RunToBreak();
        Assert.That(m.Data[21], Is.EqualTo(0x5A));
    }

    [TestCase(true, 1, Description = "Extended standby clamps (9aafaf4): the clamp falling on PB0 high as the sleep begins sets PCIF0 when it ends (docs/compat/index.md)")]
    [TestCase(false, 0, Description = "Extended standby: PB0 low throughout sets no PCIF0")]
    public void ClampEdgeInExtendedStandby(bool high, int expected)
    {
        // PCMSK0 bit 0 with PCIE0 clear; INT0 low level (enabled) wakes
        var m = new ArduinoMegaSimulation();
        m.PortB.SetPinValue(0, high);
        m.PortD.SetPinValue(0, true);
        m.WithAsm($@"
            jmp main
            .org 0x04
            clr r17
            out 0x1D, r17
            reti
            .org 0x200
        main:
            ldi r16, 0x01
            sts 0x6B, r16
            ldi r16, 0x07
            out 0x1B, r16
            ldi r16, 0x01
            out 0x1D, r16
            ldi r16, {ExtStandby}
            out 0x33, r16
            sei
            sleep
            in r20, 0x1B
            break
        ");
        m.RunCycles(200);
        Assert.That(m.Cpu.IsSleeping, Is.True);
        m.PortD.SetPinValue(0, false);
        m.RunToBreak();
        Assert.That(m.Data[20] & 1, Is.EqualTo(expected));
    }

    [Test(Description = "Table 13-31 PK7 (DIEOE = PCINT23 • PCIE2, DIEOV = 1) with DIDR2 (496daed): PCMSK2 bit 7 alone, or PCIE2 alone, does not keep the input; both together do")]
    public void Didr2NeedsBothPcmskAndPcie()
    {
        var m = new ArduinoMegaSimulation();
        m.PortK.SetPinValue(7, true);
        Write(m, "0x7D=80 0x6D=80");
        Assert.That(m.Cpu.ReadData(0x106) >> 7, Is.Zero, "PCMSK2 alone");
        Write(m, "0x6D=00 0x68=04");
        Assert.That(m.Cpu.ReadData(0x106) >> 7, Is.Zero, "PCIE2 alone");
        Write(m, "0x6D=80");
        Assert.That(m.Cpu.ReadData(0x106) >> 7, Is.EqualTo(1), "both");
        Write(m, "0x7D=00 0x68=00");
        Assert.That(m.Cpu.ReadData(0x106) >> 7, Is.EqualTo(1), "DIDR2 cleared");
    }

    [Test(Description = "Table 13-17 PE2 and PE3 (DIEOE 0) with DIDR1 AIN0D, AIN1D: no term of the row keeps them, also with PE0's pin change interrupt (PCINT8 • PCIE1) enabled on the same port")]
    public void Didr1IsNotKeptByPcint8()
    {
        var m = new ArduinoMegaSimulation();
        m.PortE.SetPinValue(2, true);
        m.PortE.SetPinValue(3, true);
        m.PortE.SetPinValue(0, true);
        Write(m, "0x7F=03 0x6C=01 0x68=02");
        Assert.That(m.Cpu.ReadData(0x2C) & 0x0D, Is.EqualTo(0x01), "PE3:2 read 0, PE0 reads 1");
    }

    [Test(Description = "Table 13-29 PJ0 (DIEOE = PCINT9 • PCIE1): PCMSK1 bit 0 is PE0's PCINT8, so it keeps no input of port J in power-down; PJ0 stays clamped and its pulse sets no PCIF1")]
    public void Pcint8DoesNotKeepPortJ()
    {
        var m = new ArduinoMegaSimulation();
        m.PortJ.SetPinValue(0, false);
        m.PortE.SetPinValue(0, false);
        m.PortD.SetPinValue(0, true);
        // PCMSK1 = 0x03: PCINT8 (PE0) and PCINT9 (PJ0); PCIE1 clear; INT0 low level wakes
        m.WithAsm($@"
            jmp main
            .org 0x04
            clr r17
            out 0x1D, r17
            reti
            .org 0x200
        main:
            ldi r16, 0x03
            sts 0x6C, r16
            ldi r16, 0x07
            out 0x1B, r16
            ldi r16, 0x01
            out 0x1D, r16
            ldi r16, {PowerDown}
            out 0x33, r16
            sei
            sleep
            in r20, 0x1B
            break
        ");
        m.RunCycles(200);
        m.PortJ.SetPinValue(0, true);
        m.RunCycles(10);
        m.PortJ.SetPinValue(0, false);
        m.RunCycles(10);
        m.PortD.SetPinValue(0, false);
        m.RunToBreak();
        Assert.That(m.Data[20] & 0x02, Is.Zero);
    }
}
