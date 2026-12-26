using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Every change of the USI's wire mode is one change of the port: no pin it touches pulses on the way, entering or leaving,
/// with a timer output on the pin or without (ATtiny25/45/85 Table 10-5, ATtiny24/44/84 Table 10-4).
/// </summary>
[TestFixture]
public class UsiWireModeTransitionTests
{
    const ushort USICR = 0x2D, USISR = 0x2E, USIDR = 0x2F;

    // pins: DO, SDA/DI, SCL/USCK
    static IEnumerable<TestCaseData> Cases()
    {
        foreach (var chip in new[] { "85", "84" })
        foreach (var port in new byte[] { 0x00, 0xff })
        foreach (var usidr in new byte[] { 0x00, 0x80 })
        foreach (var timer in new int[] { 0, 1, 2 })   // none, a timer output low, high on SDA (and on DO for the ATtiny84)
        foreach (var from in new[] { 0, 1, 2, 3 })
        foreach (var to in new[] { 0, 1, 2, 3 })
        {
            if (from == to) continue;
            yield return new TestCaseData(chip, port, usidr, timer, from, to)
                .SetName($"ATtiny{chip} PORT={port:X2} USIDR={usidr:X2} timer={timer} USIWM {from}->{to}");
        }
    }

    [TestCaseSource(nameof(Cases))]
    public void NoPinPulses(string chip, byte port, byte usidr, int timer, int from, int to)
    {
        AVR8Sharp.Core.Cpu cpu;
        GpioPort gpio;
        byte[] pins;
        ushort ddrAddress, portAddress;
        if (chip == "85")
        {
            var sim = new ATtiny85Simulation();
            cpu = sim.Cpu; gpio = sim.PortB; pins = [1, 0, 2]; ddrAddress = 0x37; portAddress = 0x38;
            if (timer != 0)
            {
                cpu.WriteData(0x4A, (byte)(timer == 2 ? 0xC0 : 0x80));   // COM0A: set or clear on match (OC0A on PB0, SDA)
                cpu.WriteData(0x53, 0x80);                               // FOC0A
            }
        }
        else
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            cpu = sim.Cpu; gpio = sim.PortA; pins = [5, 6, 4]; ddrAddress = 0x3A; portAddress = 0x3B;
            if (timer != 0)
            {
                cpu.WriteData(0x4F, (byte)(timer == 2 ? 0xF0 : 0xA0));   // COM1A and COM1B: set or clear (OC1A on PA6, OC1B on PA5)
                cpu.WriteData(0x42, 0xC0);                               // FOC1A, FOC1B
            }
        }

        var mask = (byte)((1 << pins[0]) | (1 << pins[1]) | (1 << pins[2]));
        cpu.WriteData(portAddress, (byte)(port & mask));
        cpu.WriteData(ddrAddress, mask);
        cpu.WriteData(USIDR, usidr);
        cpu.WriteData(USICR, (byte)(from << 4));
        cpu.WriteData(USISR, 0xF0);
        var levels = pins.Select(_ => new List<bool>()).ToArray();
        for (var i = 0; i < pins.Length; i++)
        {
            var list = levels[i];
            gpio.AddPinInputListener(pins[i], list.Add);
        }

        cpu.WriteData(USICR, (byte)(to << 4));

        Assert.Multiple(() =>
        {
            for (var i = 0; i < pins.Length; i++)
                Assert.That(levels[i], Has.Count.LessThanOrEqualTo(1), $"pin {pins[i]}: {string.Join(", ", levels[i])}");
        });
    }
}
