using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q), Table 13-8 PB3:0, DI = SPI MSTR INPUT, SPI SLAVE INPUT, SCK INPUT, SPI SS, on the Mega preset:
/// a slave clocked from the pins of port B (SS = PB0, SCK = PB1, MOSI = PB2, MISO = PB3).
/// </summary>
[TestFixture]
public class Audit4M2560C_SpiPinsTests
{
    [Test(Description = "Table 13-8: DI of PB2 = SPI SLAVE INPUT, PB1 = SCK INPUT, PB0 = SPI SS; PB3's PVOV = SPI SLAVE OUTPUT: a slave exchanges a byte through the pins of port B")]
    public void SlaveExchangesThroughPortB()
    {
        var m = new ArduinoMegaSimulation();
        m.PortB.SetPinValue(0, true);
        m.PortB.SetPinValue(1, false);
        m.Cpu.WriteData(0x24, 0x08);      // DDB3: MISO an output
        m.Cpu.WriteData(0x4C, 0x40);      // SPCR: SPE, slave
        m.Cpu.WriteData(0x4E, 0xC3);      // SPDR
        m.RunCycles(4);
        m.PortB.SetPinValue(0, false);
        m.RunCycles(4);
        var miso = 0;
        for (var i = 0; i < 8; i++) {
            m.PortB.SetPinValue(2, (0x5A & (0x80 >> i)) != 0);
            m.RunCycles(4);
            if ((m.Cpu.ReadData(0x23) & 0x08) != 0) miso |= 0x80 >> i;
            m.PortB.SetPinValue(1, true);
            m.RunCycles(4);
            m.PortB.SetPinValue(1, false);
            m.RunCycles(4);
        }
        Assert.That(miso, Is.EqualTo(0xC3), "MISO carried SPDR");
        Assert.That(m.Cpu.ReadData(0x4D) & 0x80, Is.EqualTo(0x80), "SPIF");
        Assert.That(m.Cpu.ReadData(0x4E), Is.EqualTo(0x5A), "MOSI shifted in");
    }

    [Test(Description = "Table 13-8 PB3: DI = SPI MSTR INPUT: a master on the Mega preset with no byte-level device shifts its byte in from PB3")]
    public void MasterShiftsInFromPb3()
    {
        var m = new ArduinoMegaSimulation();
        m.Spi.OnTransfer = null!;
        const int reply = 0x96;
        var bit = 0;
        m.PortB.SetPinValue(3, (reply & 0x80) != 0);
        m.PortB.AddListener((value, previous) => {
            if (((value ^ previous) & 0x02) != 0 && (value & 0x02) == 0 && ++bit < 8)
                m.PortB.SetPinValue(3, (reply & (0x80 >> bit)) != 0);
        });
        m.Cpu.WriteData(0x24, 0x07);      // SS, SCK, MOSI outputs
        m.Cpu.WriteData(0x4C, 0x51);      // SPE, MSTR, SPR0
        m.Cpu.WriteData(0x4E, 0x00);
        m.RunCycles(m.Spi.TransferCycles + 4);
        Assert.That(m.Cpu.ReadData(0x4D) & 0x80, Is.EqualTo(0x80), "SPIF");
        Assert.That(m.Cpu.ReadData(0x4E), Is.EqualTo(reply));
    }
}
