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
}
