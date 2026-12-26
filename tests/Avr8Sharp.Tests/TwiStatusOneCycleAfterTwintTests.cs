using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P 22.5.5 Control Unit: "When an event requiring the attention of the application occurs on the TWI bus, the TWI
/// Interrupt Flag (TWINT) is asserted. In the next clock cycle, the TWI Status Register (TWSR) is updated with a status code
/// identifying the event." A read of TWSR sampled in the cycle TWINT rises sees 0xF8 still; the emulator shows the new
/// status in that cycle (from the fourth datasheet audit).
/// </summary>
[TestFixture]
public class TwiStatusOneCycleAfterTwint : AvrTestBase
{
    const int PINC = 0x26;
    const int TWSR = 0xb9;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWSTA = 0x20;
    const int TWINT = 0x80;

    private GpioPort _portC = null!;

    protected override void SetupPeripherals()
    {
        _portC = new GpioPort(Cpu, GpioPort.PortCConfig);
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
    }

    private TwiPeripheral _twi = null!;

    [Test(Description = "22.5.5: \"TWINT is asserted. In the next clock cycle, the TWI Status Register (TWSR) is updated with a status code " +
                        "identifying the event\". A master's START on the pins: at the end of the cycle TWINT rises TWSR still reads 0xF8, " +
                        "and 0x08 one cycle later")]
    public void TwsrUpdatedTheCycleAfterTwint()
    {
        _portC.SetPinValue(4, true);
        _portC.SetPinValue(5, true);
        Cpu.WriteData(TWCR, TWEN);
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
        var i = 0;
        for (; i < 1000 && (Cpu.Mmio.Data[TWCR] & TWINT) == 0; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
        Assert.That(i, Is.LessThan(1000), "TWINT rose");
        var statusInTheTwintCycle = Cpu.ReadData(TWSR) & 0xf8;
        Cpu.Cycles++;
        Cpu.Tick();

        Assert.Multiple(() =>
        {
            Assert.That(statusInTheTwintCycle, Is.EqualTo(0xf8), "TWSR not yet updated in the cycle TWINT is asserted");
            Assert.That(Cpu.ReadData(TWSR) & 0xf8, Is.EqualTo(0x08), "updated in the next clock cycle");
        });
    }

    [Test(Description = "ATmega2560 24.5.5, the same sentence: \"In the next clock cycle, the TWI Status Register (TWSR) is updated\". SCL on PD0, SDA on PD1")]
    public void Mega2560_TwsrUpdatedTheCycleAfterTwint()
    {
        var cpu = new AVR8Sharp.Core.Cpu(new ushort[0x100], 8192);
        var portD = new GpioPort(cpu, GpioPort.Mega2560PortDConfig);
        _ = new TwiPeripheral(cpu, TwiPeripheral.Mega2560TwiConfig, DefaultFreq);
        portD.SetPinValue(0, true);
        portD.SetPinValue(1, true);
        cpu.WriteData(TWCR, TWEN);
        cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
        var i = 0;
        for (; i < 1000 && (cpu.Mmio.Data[TWCR] & TWINT) == 0; i++)
        {
            cpu.Cycles++;
            cpu.Tick();
        }
        Assert.That(i, Is.LessThan(1000), "TWINT rose");
        var statusInTheTwintCycle = cpu.ReadData(TWSR) & 0xf8;
        cpu.Cycles++;
        cpu.Tick();

        Assert.Multiple(() =>
        {
            Assert.That(statusInTheTwintCycle, Is.EqualTo(0xf8), "TWSR not yet updated in the cycle TWINT is asserted");
            Assert.That(cpu.ReadData(TWSR) & 0xf8, Is.EqualTo(0x08), "updated in the next clock cycle");
        });
    }

    [Test(Description = "A host sees the status at once in Mmio.Data and Status; the firmware answering in the TWINT cycle (TWDR and TWCR written before TWSR shows 0x08) still sends the address, and TWSR reads 0xF8 until the next status")]
    public void HostSeesItAtOnce_FirmwareAnsweringInThatCycle()
    {
        const int TWDR = 0xbb;
        _portC.SetPinValue(4, true);
        _portC.SetPinValue(5, true);
        Cpu.WriteData(TWCR, TWEN);
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
        for (var i = 0; i < 1000 && (Cpu.Mmio.Data[TWCR] & TWINT) == 0; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
        Assert.That((Cpu.Mmio.Data[TWSR] & 0xf8, _twi.Status), Is.EqualTo((0x08, 0x08)), "a host reads the status at once");
        Assert.That(Cpu.ReadData(TWSR) & 0xf8, Is.EqualTo(0xf8), "the CPU in that cycle does not");

        Cpu.WriteData(TWDR, 0xA4);
        Cpu.WriteData(TWCR, TWINT | TWEN);
        Cpu.Cycles++;
        Cpu.Tick();
        Assert.That(Cpu.ReadData(TWSR) & 0xf8, Is.EqualTo(0xf8), "between states");
        for (var i = 0; i < 1000 && (Cpu.Mmio.Data[TWCR] & TWINT) == 0; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
        Cpu.Cycles++;
        Cpu.Tick();
        Assert.That(Cpu.ReadData(TWSR) & 0xf8, Is.EqualTo(0x20), "SLA+W sent, nobody answered");
    }
}
