using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) 7.3.1 and 7.5.1 on the Uno preset: SREG and SP as firmware reads them after a reset, and
/// the bits of SPH.
/// </summary>
[TestFixture]
public class Mega328StackPointerAndSregOnTheUnoTests
{
    [Test(Description = "7.5: \"Initial Stack Pointer value equals the last address of the internal SRAM\" (RAMEND 0x08FF, Table 8-3); " +
                        "7.5.1: SPH and SPL initial value RAMEND, SP15..SP8 R/W; 7.3.1 SREG initial value 0")]
    public void AfterReset_SpIsRamend_SregZero_AndSphKeepsEveryBit()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
        in r16, 0x3d
        in r17, 0x3e
        in r18, 0x3f
        ldi r20, 0xff
        out 0x3e, r20
        in r19, 0x3e
        break");
        uno.Reset();
        uno.RunToBreak();
        Assert.That((uno.Data[16], uno.Data[17], uno.Data[18], uno.Data[19]), Is.EqualTo(((byte)0xFF, (byte)0x08, (byte)0x00, (byte)0xFF)));
    }
}
