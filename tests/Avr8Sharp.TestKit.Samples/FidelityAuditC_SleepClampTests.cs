using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560, 13.2.5 Digital Input Enable and Sleep Modes: "the digital input signal can be clamped to ground at the
/// input of the schmitt-trigger. The signal denoted SLEEP in the figure, is set by the MCU Sleep Controller in
/// Power-down mode, Power-save mode, and Standby mode ... SLEEP is also overridden by various other alternate functions
/// as described in Alternate Port Functions". For the pin change pins the override is DIEOE = PCINTn • PCIEx, DIEOV = 1
/// (Tables 13-7, 13-8, 13-17, 13-28, 13-29, 13-31, 13-32), and the pin change logic takes that digital input (DI:
/// "PCINTn INPUT"). With PCIEx clear, the pin is clamped in power-down and a pulse on it is not seen: no PCIF.
/// </summary>
[TestFixture]
public class FidelityAuditC_SleepClampTests
{
    [Test(Description = "13.2.5 + Table 13-8 (DIEOE = PCINT0 • PCIE0): with PCIE0 clear PB0 is clamped in power-down; a pulse on it during the sleep sets no PCIF0")]
    public void PulseOnClampedPinChangePinSetsNoFlag()
    {
        var mega = new ArduinoMegaSimulation();
        mega.PortB.SetPinValue(0, false);
        mega.PortD.SetPinValue(0, true);
        mega.WithAsm(@"
            jmp main
            .org 0x04
            clr r17
            out 0x1D, r17      ; EIMSK = 0
            reti
            .org 0x200
        main:
            ldi r16, 0x01
            sts 0x6B, r16      ; PCMSK0 = PCINT0 (PB0); PCICR stays 0
            out 0x1D, r16      ; EIMSK = INT0, low level (EICRA = 0)
            ldi r16, 0x05
            out 0x33, r16      ; SMCR = power-down | SE
            sei
            sleep
            in r20, 0x1B       ; PCIFR
            break
        ");
        mega.RunCycles(200);
        Assert.That(mega.Cpu.IsSleeping, Is.True, "asleep in power-down");
        mega.PortB.SetPinValue(0, true);
        mega.RunCycles(10);
        mega.PortB.SetPinValue(0, false);
        mega.RunCycles(10);
        // Wake with a low level on INT0, whose input stays enabled (DIEOE = INT0 ENABLE)
        mega.PortD.SetPinValue(0, false);
        mega.RunToBreak();
        Assert.That(mega.Data[20] & 0x01, Is.Zero, "PCIF0 after a pulse on a clamped pin");
    }
    // The clamp falls on a high pin as the sleep begins and lets it rise as it ends: the pin change logic, which takes the
    // clamped input, sees both, as the INTn pins do ("the clamping in these sleep mode produces the requested logic change")
    [Test(Description = "13.2.5: a clamped pin change pin that is high through the sleep sets PCIF0 when the sleep ends")]
    public void HighClampedPinChangePinSetsTheFlagOnWaking()
    {
        var mega = new ArduinoMegaSimulation();
        mega.PortB.SetPinValue(0, true);
        mega.PortD.SetPinValue(0, true);
        mega.WithAsm(@"
            jmp main
            .org 0x04
            clr r17
            out 0x1D, r17      ; EIMSK = 0
            reti
            .org 0x200
        main:
            ldi r16, 0x01
            sts 0x6B, r16      ; PCMSK0 = PCINT0 (PB0); PCICR stays 0
            out 0x1B, r16      ; PCIFR: clear PCIF0
            out 0x1D, r16      ; EIMSK = INT0, low level (EICRA = 0)
            ldi r16, 0x05
            out 0x33, r16      ; SMCR = power-down | SE
            sei
            sleep
            in r20, 0x1B       ; PCIFR
            break
        ");
        mega.RunCycles(200);
        Assert.That(mega.Cpu.IsSleeping, Is.True, "asleep in power-down");
        mega.PortD.SetPinValue(0, false);
        mega.RunToBreak();
        Assert.That(mega.Data[20] & 0x01, Is.EqualTo(0x01), "PCIF0 after the wake-up");
    }
}
