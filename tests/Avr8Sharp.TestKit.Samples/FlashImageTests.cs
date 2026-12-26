using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>What flash holds around the image a test loads.</summary>
[TestFixture]
public class FlashImageTests
{
    [Test(Description = "Flash is erased, 0xFF, where no image put a byte; a second image replaces the first unless it is told to keep it")]
    public void ErasedFlashAndASecondImage()
    {
        var uno = new ArduinoUnoSimulation();
        Assert.That(uno.Cpu.ProgBytes[0x1000], Is.EqualTo(0xFF), "a blank board");

        uno.WithHex(":0400000001020304F2\n:00000001FF");
        uno.WithHex(":047E0000AABBCCDD70\n:00000001FF", erase: false);   // where the Uno's bootloader starts
        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.ProgBytes[0], Is.EqualTo(0x01), "the sketch stayed");
            Assert.That(uno.Cpu.ProgBytes[0x7E00], Is.EqualTo(0xAA));
            Assert.That(uno.Cpu.ProgBytes[4], Is.EqualTo(0xFF));
        });

        uno.WithHex(":0400000011121314B2\n:00000001FF");
        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.ProgBytes[0], Is.EqualTo(0x11));
            Assert.That(uno.Cpu.ProgBytes[0x7E00], Is.EqualTo(0xFF), "a plain load erases the chip first");
        });
    }

    // "If Interrupt Vectors are placed in the Application section and Boot Lock bit BLB12 is programed, interrupts
    // are disabled while executing from the Boot Loader section": the Uno's lock byte, 0xCF, programs BLB12
    [TestCase(0xCF, false, TestName = "With the Uno's lock bits, code in the boot section takes no interrupt")]
    [TestCase(0xFF, true, TestName = "With the boot lock bits unprogrammed, code in the boot section takes interrupts")]
    public void BootLockBitsDisableInterruptsInTheBootSection(int lockBits, bool served)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            jmp  boot
        .org 0x40               ; TIMER0 OVF
            inc  r21
            reti
        .org 0x7E00             ; the boot section of the Uno: 256 words
        boot:
            ldi  r16, 0x01
            sts  0x6E, r16      ; TIMSK0 = TOIE0
            out  0x25, r16      ; TCCR0B = clk/1
            sei
        loop:
            rjmp loop
        ");
        uno.SelfProgramming.LockBits = (byte)lockBits;

        uno.RunCycles(2000);

        Assert.That(uno.Data[21], served ? Is.GreaterThan(5) : Is.Zero);
    }
}
