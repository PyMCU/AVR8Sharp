using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// One digital input per pin, with one enable in the deep sleep modes: DIEOE is the OR of the terms of the pin's row, and
/// every function behind the input (the external interrupt, the pin change logic, the USI) sees the same clamped or
/// unclamped signal. ATmega328P Table 14-11, PD2: "DIEOE = INT0 ENABLE + PCINT18 • PCIE2", "DIEOV = 1"; ATtiny84 Table
/// 10-8, PB2: "PCINT10 • PCIE1 + INT0"; and "SLEEP is overridden for port pins enabled as external interrupt pins".
/// </summary>
[TestFixture]
public class SleepClampCrossTests
{
    // Uno: INT0 and INT1 vectors return clearing EIMSK; main sets PCMSK2, PCICR, EICRA and EIMSK, sleeps in power-down,
    // then reads PCIFR into r20 and EIFR into r21
    private static string UnoFirmware(int pcmsk2, int pcicr, int eicra, int eimsk, int smcr = 0x05) => $@"
            jmp main
            .org 0x04
            clr r17
            out 0x1D, r17
            reti
            .org 0x08
            clr r17
            out 0x1D, r17
            reti
            .org 0x100
        main:
            ldi r16, {pcmsk2}
            sts 0x6D, r16
            ldi r16, {pcicr}
            sts 0x68, r16
            ldi r16, {eicra}
            sts 0x69, r16
            ldi r16, 0x07
            out 0x1B, r16
            ldi r16, 0x03
            out 0x1C, r16
            ldi r16, {eimsk}
            out 0x1D, r16
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
            in r20, 0x1B
            in r21, 0x1C
            break
        ";

    [Test(Description = "PD2 high through a power-down with INT0 enabled, PCINT18 in PCMSK2 and PCIE2 clear: no PCIF2 when the chip wakes")]
    public void Int0EnabledPinIsNotClampedSoNoPcifOnWaking()
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortD.SetPinValue(2, true);
        uno.PortD.SetPinValue(3, true);
        uno.WithAsm(UnoFirmware(pcmsk2: 0x04, pcicr: 0, eicra: 0, eimsk: 0x03));
        uno.RunCycles(300);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep in power-down");
        uno.PortD.SetPinValue(3, false);   // INT1 low level wakes the chip
        uno.RunToBreak();
        Assert.That(uno.Data[20] & 0x04, Is.Zero, "PCIF2: PD2 never changed and its input was kept by INT0 ENABLE");
    }

    [Test(Description = "A pulse on PD2 during a power-down with INT0 enabled (rising edge) reaches the pin change logic: PCIF2 set although PCIE2 is clear")]
    public void Int0EnabledPinFeedsThePinChangeLogic()
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortD.SetPinValue(2, false);
        uno.WithAsm(UnoFirmware(pcmsk2: 0x04, pcicr: 0, eicra: 0x03, eimsk: 0x01));
        uno.RunCycles(300);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep in power-down");
        uno.PortD.SetPinValue(2, true);
        uno.RunCycles(10);
        uno.PortD.SetPinValue(2, false);
        uno.RunToBreak();
        Assert.That(uno.Data[20] & 0x04, Is.EqualTo(0x04), "PCIF2");
    }

    [Test(Description = "An enabled pin change interrupt keeps PD2's input on: a masked INT0 (rising edge) on a high PD2 gets no INTF0 at the wake-up")]
    public void EnabledPinChangeKeepsAMaskedInt0Unclamped()
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortD.SetPinValue(2, true);
        uno.PortD.SetPinValue(3, true);
        uno.WithAsm(UnoFirmware(pcmsk2: 0x04, pcicr: 0x04, eicra: 0x03, eimsk: 0x02));
        uno.RunCycles(300);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep in power-down");
        uno.PortD.SetPinValue(3, false);   // INT1 low level wakes the chip
        uno.RunToBreak();
        Assert.That(uno.Data[21] & 0x01, Is.Zero, "INTF0");
    }

    // ATtiny84 and ATtiny85: INT0 on PB2 enabled (low level), PB2's pin change bit set, its group's PCIE clear; the
    // watchdog interrupt wakes the chip from power-down. GIFR into r20.
    private static string TinyFirmware(int pcmskIo, int wdtVectorByte) => $@"
            rjmp main
            reti
            .org {wdtVectorByte}
            reti
            .org 0x40
        main:
            ldi r16, 0x04
            out {pcmskIo}, r16
            ldi r16, 0x70
            out 0x3A, r16
            ldi r16, 0x40
            out 0x3B, r16      ; GIMSK: INT0 only
            out 0x21, r16      ; WDTCR/WDTCSR: WDIE, 16 ms
            ldi r16, 0x30
            out 0x35, r16      ; MCUCR: SE, power-down, INT0 low level
            sei
            sleep
            in r20, 0x3A
            break
        ";

    [Test(Description = "ATtiny84 Table 10-8, PB2: \"PCINT10 • PCIE1 + INT0\": with INT0 enabled PB2 is not clamped, so a steady high sets no PCIF1")]
    public void Attiny84_Int0KeepsPb2Unclamped()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.PortB.SetPinValue(2, true);
        tiny.WithAsm(TinyFirmware(pcmskIo: 0x20, wdtVectorByte: 0x08));
        tiny.RunCycles(300);
        Assert.That(tiny.Cpu.IsSleeping, Is.True, "asleep in power-down");
        tiny.RunToBreak(1_000_000);
        Assert.That(tiny.Data[20] & 0x20, Is.Zero, "PCIF1");
    }

    // The ATtiny85's row for PB2 (Table 10-5) has no INT0 term, but "SLEEP is overridden for port pins enabled as external
    // interrupt pins" and INT0's level wakes the chip from power-down (Table 7-1): the input is kept
    [Test(Description = "ATtiny85: with INT0 enabled PB2 is not clamped, so a steady high sets no PCIF")]
    public void Attiny85_Int0KeepsPb2Unclamped()
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(2, true);
        tiny.WithAsm(TinyFirmware(pcmskIo: 0x15, wdtVectorByte: 0x18));
        tiny.RunCycles(300);
        Assert.That(tiny.Cpu.IsSleeping, Is.True, "asleep in power-down");
        tiny.RunToBreak(1_000_000);
        Assert.That(tiny.Data[20] & 0x20, Is.Zero, "PCIF");
    }

    [Test(Description = "ATtiny85: PB2 with neither INT0 nor its pin change interrupt enabled is clamped, so a steady high sets PCIF at the wake-up")]
    public void Attiny85_ClampedPb2SetsPcifOnWaking()
    {
        var tiny = new ATtiny85Simulation();
        tiny.PortB.SetPinValue(2, true);
        tiny.WithAsm(TinyFirmware(pcmskIo: 0x15, wdtVectorByte: 0x18).Replace("ldi r16, 0x40\n            out 0x3B, r16      ; GIMSK: INT0 only", "ldi r16, 0x40\n            out 0x3B, r1"));
        tiny.RunCycles(300);
        tiny.RunToBreak(1_000_000);
        Assert.That(tiny.Data[20] & 0x20, Is.EqualTo(0x20), "PCIF");
    }

    // ATmega328P 10.8: extended standby "is identical to Power-save with the exception that the Oscillator is kept
    // running", and 10.10.6: "In sleep modes where both the I/O clock (clkI/O) and the ADC clock (clkADC) are stopped,
    // the input buffers of the device will be disabled"
    [Test(Description = "Uno, extended standby: a pulse on PD2 with PCINT18 set and PCIE2 clear is clamped away, no PCIF2")]
    public void Uno_ExtendedStandbyClamps()
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortD.SetPinValue(2, false);
        uno.PortD.SetPinValue(3, true);
        uno.WithAsm(UnoFirmware(pcmsk2: 0x04, pcicr: 0, eicra: 0, eimsk: 0x02, smcr: 0x0F));
        uno.RunCycles(300);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep in extended standby");
        uno.PortD.SetPinValue(2, true);
        uno.RunCycles(10);
        uno.PortD.SetPinValue(2, false);
        uno.RunCycles(10);
        uno.PortD.SetPinValue(3, false);   // INT1 low level wakes the chip
        uno.RunToBreak();
        Assert.That(uno.Data[20] & 0x04, Is.Zero, "PCIF2");
    }
}
