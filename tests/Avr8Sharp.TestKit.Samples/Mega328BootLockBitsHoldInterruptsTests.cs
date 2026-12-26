using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) 12.5.1 note: "If Interrupt Vectors are placed in the Boot Loader section and Boot Lock bit
/// BLB02 is programmed, interrupts are disabled while executing from the Application section. If Interrupt Vectors are
/// placed in the Application section and Boot Lock bit BLB12 is programmed, interrupts are disabled while executing from
/// the Boot Loader section." By firmware on the Uno: an INT0 low level pending with I set, the code running in the
/// section whose interrupts the lock bit holds, then jumping to the other one.
/// </summary>
[TestFixture]
public class Mega328BootLockBitsHoldInterruptsTests
{
    // Boot section of 256 words at 0x3F00 (byte 0x7E00), BOOTRST unprogrammed. INT0's vector (in the section IVSEL
    // selects) copies r21 into r20 and masks INT0. r21 = 1 is written in the first section just before the jump.
    private static string Firmware(bool ivsel) => $@"
            jmp main
            .org 0x04
            mov r20, r21
            out 0x1D, r1
            reti
            .org 0x100
        main:
            clr r1
            ldi r16, 1
            ldi r17, 2
            out 0x35, r16
            out 0x35, r{(ivsel ? 17 : 1)}
            out 0x1D, r16
            jmp {(ivsel ? "first" : "boot")}
        first:
            sei
            nop
            nop
            nop
            ldi r21, 1
            jmp boot
        back:
            nop
            nop
            break
            .org 0x7E04
            mov r20, r21
            out 0x1D, r1
            reti
            .org 0x7E40
        boot:
            {(ivsel ? "nop" : "sei")}
            nop
            nop
            nop
            {(ivsel ? "nop\nnop\nbreak" : "ldi r21, 1\njmp back")}
        ";

    [TestCase(false, 0xFF, 0, TestName = "Uno, vectors in the application, no lock: INT0 is taken in the boot section")]
    [TestCase(false, 0xDF, 1, TestName = "Uno, vectors in the application, BLB12 programmed: INT0 waits for the application section")]
    [TestCase(true, 0xFF, 0, TestName = "Uno, vectors in the boot section, no lock: INT0 is taken in the application section")]
    [TestCase(true, 0xF7, 1, TestName = "Uno, vectors in the boot section, BLB02 programmed: INT0 waits for the boot section")]
    public void LockBitHoldsInterruptsInTheOtherSection(bool ivsel, int lockBits, int marker)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.HighFuse = 0xDF;
        uno.SelfProgramming.LowFuse = 0xE2;
        uno.Reset();
        uno.SelfProgramming.LockBits = (byte)lockBits;
        uno.PortD.SetPinValue(2, false);
        uno.Data[20] = 0xEE;
        uno.WithAsm(Firmware(ivsel));
        uno.RunToBreak(10_000);
        Assert.That(uno.Data[20], Is.EqualTo(marker), "r21 when INT0 was taken (0: in the first section)");
    }
}
