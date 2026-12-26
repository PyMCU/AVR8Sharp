using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapter 13: "if enabled, the interrupts will trigger even if the INT0 and INT1 or PCINT23...0
/// pins are configured as outputs", in a sleep mode that clamps the inputs: OC2B toggling PD3 from Timer/Counter2, which
/// runs in power-save (10.6), reaches INT1 and PCINT19 through the input their enables keep (Table 14-11 PD3, DIEOE =
/// INT1 ENABLE + PCINT19 • PCIE2, DIEOV = 1).
/// </summary>
[TestFixture]
public class Mega328OutputPinWakesFromPowerSaveTests
{
    // Timer/Counter2 in CTC, TOP OCR2A = 10, OC2B toggled at 5: PD3 changes every 11 cycles. r23 = 1 from INT1 (byte
    // 0x04), r24 = 1 from PCINT2 (byte 0x14); r25 = 1 once the main line passes the SLEEP.
    private static string Firmware(int eicra, int eimsk, int pcmsk2, int pcicr) => $@"
            jmp main
            .org 0x04
            ldi r23, 1
            clr r16
            out 0x1D, r16
            reti
            .org 0x14
            ldi r24, 1
            clr r16
            sts 0x68, r16
            reti
            .org 0x100
        main:
            sbi 0x0A, 3
            ldi r16, 10
            sts 0xB3, r16
            ldi r16, 5
            sts 0xB4, r16
            ldi r16, {eicra}
            sts 0x69, r16
            ldi r16, {pcmsk2}
            sts 0x6D, r16
            ldi r16, {pcicr}
            sts 0x68, r16
            ldi r16, 0x03
            out 0x1C, r16
            ldi r16, 0x07
            out 0x1B, r16
            ldi r16, {eimsk}
            out 0x1D, r16
            ldi r16, 0x07
            out 0x33, r16
            ldi r16, 0x12
            sts 0xB0, r16
            ldi r16, 0x01
            sei
            sts 0xB1, r16
            sleep
            ldi r25, 1
            break";

    [TestCase(0x04, 0x02, 0x00, 0x00, 1, 0, TestName = "Uno power-save: OC2B toggling PD3 wakes the chip through INT1 (any change)")]
    [TestCase(0x00, 0x00, 0x08, 0x04, 0, 1, TestName = "Uno power-save: OC2B toggling PD3 wakes the chip through PCINT19")]
    public void Oc2bOnPd3WakesFromPowerSave(int eicra, int eimsk, int pcmsk2, int pcicr, int int1, int pcint2)
    {
        var uno = new ArduinoUnoSimulation();
        var slept = new List<byte>();
        uno.Cpu.OnSleep += slept.Add;
        uno.WithAsm(Firmware(eicra, eimsk, pcmsk2, pcicr));
        uno.RunToBreak(100_000);
        Assert.That(slept, Is.EqualTo(new byte[] { 3 }), "slept once, in power-save");
        Assert.That((uno.Data[23], uno.Data[24], uno.Data[25]), Is.EqualTo((int1, pcint2, 1)));
    }
}
