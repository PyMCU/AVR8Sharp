using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The transmitter runs on txclk (ATmega328P datasheet, Internal Clock Generation, Figure 20-2): "The Transmitter
/// divides the baud rate generator clock output by 2, 8 or 16 depending on mode". A byte written to an idle
/// transmitter starts on the next tick of txclk, and UDRE is clear until then.
/// </summary>
[TestFixture]
public class UsartTransmitterClock : AvrTestBase
{
    [Test(Description = "USART, ATmega328P 20.3.1 Internal Clock Generation: \"The Transmitter divides the baud rate generator clock output by 2, 8 or 16 " +
                        "depending on mode\" (txclk, Figure 20-2): frames are shifted on txclk ticks, so UDR0 writes one and two clocks apart cannot " +
                        "all give frames that end one and two clocks apart")]
    public void Transmitter_FramesOnTheTxclkGrid()
    {
        const int UCSR0A = 0xc0, UCSR0B = 0xc1, UBRR0L = 0xc4, UDR0 = 0xc6, TXC = 0x40, TXEN = 0x08;
        var ends = new List<ulong>();
        for (var k = 0; k < 3; k++)
        {
            var cpu = new AvrCpu(new ushort[1024], 8192);
            _ = new UsartPeripheral(cpu, UsartPeripheral.Usart0Config, DefaultFreq);
            cpu.WriteData(UBRR0L, 0); // baud rate generator ticks every clock, txclk every 16
            cpu.WriteData(UCSR0B, TXEN);
            while (cpu.Cycles < 100 + (ulong)k)
            {
                cpu.Cycles++;
                cpu.Tick();
            }
            cpu.WriteData(UDR0, 0x55);
            while ((cpu.Mmio.Data[UCSR0A] & TXC) == 0 && cpu.Cycles < 1000)
            {
                cpu.Cycles++;
                cpu.Tick();
            }
            ends.Add(cpu.Cycles);
        }
        Assert.That(ends.Distinct().Count(), Is.LessThan(3),
            $"TXC at {string.Join(", ", ends)}: the frame follows the UDR0 write cycle instead of txclk");
    }

    [Test(Description = "UBRR = 0, normal speed: txclk every 16 cycles from the UBRR0L write; a write between ticks waits for the next one with UDRE clear, and the next byte follows one frame later")]
    public void Transmitter_StartsOnTheNextTick_UdreClearUntilThen()
    {
        const int UCSR0A = 0xc0, UCSR0B = 0xc1, UBRR0L = 0xc4, UDR0 = 0xc6, TXC = 0x40, UDRE = 0x20, TXEN = 0x08;
        var cpu = new AvrCpu(new ushort[1024], 8192);
        var usart = new UsartPeripheral(cpu, UsartPeripheral.Usart0Config, DefaultFreq);
        var starts = new List<ulong>();
        usart.OnByteTransmit = _ => starts.Add(cpu.Cycles);
        cpu.WriteData(UBRR0L, 0);
        var phase = cpu.Cycles;
        cpu.WriteData(UCSR0B, TXEN);
        cpu.Cycles += 5;
        cpu.Tick();
        cpu.WriteData(UDR0, 0x55);
        Assert.That(cpu.Mmio.Data[UCSR0A] & UDRE, Is.Zero, "waiting in the buffer");
        void Step(int n) { for (var i = 0; i < n; i++) { cpu.Cycles++; cpu.Tick(); } }
        Step(10);
        Assert.That(cpu.Mmio.Data[UCSR0A] & UDRE, Is.Zero, "cycle 15: not yet");
        Step(1);
        Assert.That(cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo(UDRE), "cycle 16: in the shift register");
        cpu.WriteData(UDR0, 0x56);
        Step(160);
        Assert.That(starts, Is.EqualTo(new[] { phase + 16, phase + 176 }));
        Step(160);
        Assert.That(cpu.Mmio.Data[UCSR0A] & TXC, Is.EqualTo(TXC));
    }
}
