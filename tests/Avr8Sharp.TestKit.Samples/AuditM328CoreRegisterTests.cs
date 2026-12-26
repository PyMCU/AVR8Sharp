using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Audit of the ATmega328P register summary (DS40002061B section 36): the "Initial Value" row of every register the
/// Uno preset mounts, at power-on and after a reset. Registers with initial value "X" or "N/A" (EEAR, EEPM, PINx) and
/// OSCCAL (the calibration byte) are left out; every other one is 0 except those listed.
/// </summary>
[TestFixture]
public class AuditM328CoreRegisterTests
{
    private static readonly Dictionary<ushort, byte> NonZero = new()
    {
        [0x5D] = 0xFF, [0x5E] = 0x08,   // SP = RAMEND
        [0xB9] = 0xF8,                  // TWSR
        [0xBA] = 0xFE,                  // TWAR
        [0xBB] = 0xFF,                  // TWDR
        [0xC0] = 0x20,                  // UCSR0A: UDRE0
        [0xC2] = 0x06,                  // UCSR0C: UCSZ01:0
    };

    [TestCase(false, (byte)0x01)]
    [TestCase(true, (byte)0x03)]
    [Description("Register summary initial values; MCUSR PORF at power-on, PORF|EXTRF after an external reset")]
    public void Uno_Registers_Hold_Their_Initial_Values(bool reset, byte mcusr)
    {
        var uno = new ArduinoUnoSimulation();
        if (reset)
        {
            // Firmware leaves every register at 0xFF first
            for (ushort a = 0x20; a < 0x100; a++) if (a is not (0x5D or 0x5E)) uno.Cpu.WriteData(a, 0xFF);
            uno.Cpu.Reset();
        }
        Assert.Multiple(() =>
        {
            for (ushort a = 0x20; a < 0x100; a++)
            {
                if (a is 0x41 or 0x42 or 0x66 or 0x23 or 0x26 or 0x29) continue;
                var expected = a == 0x54 ? mcusr : NonZero.GetValueOrDefault(a);
                Assert.That(uno.Cpu.ReadData(a), Is.EqualTo(expected), $"0x{a:X2}");
            }
        });
    }
}
