using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapter 36, pp. 621 to 624: I/O 0x00 to 0x02 (data 0x20 to 0x22) are Reserved and within
/// reach of SBI, CBI, SBIC and SBIS ("Reserved I/O memory addresses should never be written", note 1). The datasheet
/// leaves what they hold open; the emulator keeps them as plain memory (docs/compat/index.md), so a bit instruction acts
/// on the stored byte and no named register changes.
/// </summary>
[TestFixture]
public class Mega328Audit5ReservedAddressBitInstructionTests
{
    [TestCase(0x00)]
    [TestCase(0x01)]
    [TestCase(0x02)]
    public void BitInstructionsOnAReservedIoAddressActOnPlainMemory(int io)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
            clr r20
            clr r21
            sbi 0x{io:X2}, 5
            in r17, 0x{io:X2}
            sbis 0x{io:X2}, 5
            inc r20
            cbi 0x{io:X2}, 5
            in r18, 0x{io:X2}
            sbic 0x{io:X2}, 5
            inc r21
            break");
        var portB = (uno.Data[0x23], uno.Data[0x24], uno.Data[0x25]);
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That((uno.Data[17], uno.Data[18]), Is.EqualTo(((byte)0x20, (byte)0x00)), "SBI then CBI on the stored byte, read by IN");
            Assert.That((uno.Data[20], uno.Data[21]), Is.EqualTo(((byte)0, (byte)0)), "SBIS skipped on the set bit, SBIC on the cleared one");
            Assert.That((uno.Data[0x23], uno.Data[0x24], uno.Data[0x25]), Is.EqualTo(portB), "PINB, DDRB, PORTB unchanged");
        });
    }
}
