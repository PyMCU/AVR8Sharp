using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Entering two-wire mode takes the value override of SDA and SCL (OverrideValue) before it makes them
/// open-drain (OpenCollector), and the port drives the pins in between: a push-pull high on a pin that PORTxn holds low.
/// ATtiny85 Table 10-5, PB2: "DDOV = (USI_SCL_HOLD + PORTB2) • DDB2" (overbars lost), "PVOV = 0": with PORTB2 = 0 and
/// DDB2 = 1 SCL is driven low from the write of USICR on, it never goes high.
/// </summary>
[TestFixture]
public class UsiModeChangeEdges : AvrTestBase
{
    const int USICR = 0x2d, USISR = 0x2e, USIDR = 0x2f;
    const int USIWM1 = 1 << 5, USIWM0 = 1 << 4, USICS1 = 1 << 3;
    const int USISIF = 1 << 7, USIPF = 1 << 5;
    const int PINB = 0x23, DDRB = 0x24, PORTB = 0x25;

    private GpioPort _portB = null!;

    protected override void SetupPeripherals()
    {
        _portB = new GpioPort(Cpu, GpioPort.PortBConfig);
        _ = new UsiPeripheral(Cpu, _portB, (int)GpioPort.PortBConfig.PIN, dataPin: 0, clockPin: 2);
    }

    [Test(Description = "SCL held low by PORTB2: entering two-wire mode with an external clock makes no SCL edge and counts nothing")]
    public void EnteringTwoWireWithSclLowMakesNoEdge()
    {
        Cpu.WriteData(DDRB, 1 << 2);
        Cpu.WriteData(PORTB, 0);
        var edges = new List<bool>();
        _portB.AddPinInputListener(2, edges.Add);

        Cpu.WriteData(USICR, USIWM1 | USICS1);

        Assert.That(edges, Is.Empty, "SCL stays low");
        Assert.That(Cpu.Mmio.Data[USISR] & 0x0f, Is.Zero, "no clock edge counted");
        Assert.That(Cpu.Mmio.Data[PINB] & 0x04, Is.Zero);
    }

    [Test(Description = "SDA held low by PORTB0 with SCL high: entering two-wire mode with USIDR bit 7 set is no start and no stop condition")]
    public void EnteringTwoWireWithSdaLowIsNoStartCondition()
    {
        // SCL released high by PORTB2, SDA an output that PORTB0 holds low; the USI's latch is 1
        Cpu.WriteData(PORTB, 1 << 2);
        Cpu.WriteData(DDRB, (1 << 2) | (1 << 0));
        Cpu.WriteData(USIDR, 0x80);
        Cpu.WriteData(USICR, USIWM0);
        var edges = new List<bool>();
        _portB.AddPinInputListener(0, edges.Add);
        // The edges of the set-up (any USCK edge sets USISIF outside two-wire mode) cleared
        Cpu.WriteData(USISR, 0xf0);

        Cpu.WriteData(USICR, USIWM1);

        Assert.That(edges, Is.Empty, "SDA stays low");
        Assert.That(Cpu.Mmio.Data[USISR] & (USISIF | USIPF), Is.Zero, "no start or stop condition");
    }
}
