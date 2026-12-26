using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// A frame given to the receiver by the host (WriteByte, SerialProbe.InjectByte) completes when its first stop bit has
/// been sampled, as one on the pins does.
/// </summary>
[TestFixture]
public class UsartInjectedFrameTiming : AvrTestBase
{
    [Test(Description = "USART byte path, ATmega328P 20.11.4 USBSn: \"This bit selects the number of stop bits to be inserted by the Transmitter. " +
                        "The Receiver ignores this setting\"; 20.7.1: \"When the first stop bit is received ... the contents of the Shift Register will " +
                        "be moved into the receive buffer\". A frame delivered by WriteByte sets RXC at the same time with one or two stop bits")]
    public void WriteByte_RxcDoesNotDependOnUsbs()
    {
        const int UCSR0A = 0xc0, UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, RXC = 0x80, RXEN = 0x10;
        var rxc = new List<ulong>();
        foreach (var ucsrc in new byte[] { 0x06, 0x0e }) // 8N1, 8N2
        {
            var cpu = new AvrCpu(new ushort[1024], 8192);
            var usart = new UsartPeripheral(cpu, UsartPeripheral.Usart0Config, DefaultFreq);
            cpu.WriteData(UBRR0L, 103);
            cpu.WriteData(UCSR0C, ucsrc);
            cpu.WriteData(UCSR0B, RXEN);
            Assert.That(usart.WriteByte(0x41), Is.True);
            while ((cpu.Mmio.Data[UCSR0A] & RXC) == 0 && cpu.Cycles < 40_000)
            {
                cpu.Cycles++;
                cpu.Tick();
            }
            rxc.Add(cpu.Cycles);
        }
        Assert.That(rxc[1], Is.EqualTo(rxc[0]), "RXC with USBS = 1 against USBS = 0");
    }

    [Test(Description = "8N1 at UBRR = 103: RXC at the third sample of the first stop bit, (9 x 16 + 9) x 104 = 15,912 cycles after the start bit, the moment the pins give")]
    public void WriteByte_RxcAtTheThirdSampleOfTheStopBit()
    {
        const int UCSR0A = 0xc0, UCSR0B = 0xc1, UBRR0L = 0xc4, RXC = 0x80, RXEN = 0x10;
        var cpu = new AvrCpu(new ushort[1024], 8192);
        var usart = new UsartPeripheral(cpu, UsartPeripheral.Usart0Config, DefaultFreq);
        cpu.WriteData(UBRR0L, 103);
        cpu.WriteData(UCSR0B, RXEN);
        Assert.That(usart.WriteByte(0x41), Is.True);
        cpu.Cycles += 15_911;
        cpu.Tick();
        Assert.That(cpu.Mmio.Data[UCSR0A] & RXC, Is.Zero);
        Assert.That(usart.WriteByte(0x42), Is.False, "still receiving");
        cpu.Cycles += 1;
        cpu.Tick();
        Assert.That(cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo(RXC));
        Assert.That(usart.WriteByte(0x42), Is.True, "free for the next frame");
    }

    [Test(Description = "Synchronous slave (XCK an input): its bit time is the master's XCK, not UBRR, so a frame given by the host is taken at once, and the next one with it")]
    public void WriteByte_SynchronousSlave_TakenAtOnce()
    {
        const int UCSR0A = 0xc0, UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, UDR0 = 0xc6, RXC = 0x80, RXEN = 0x10;
        var cpu = new AvrCpu(new ushort[1024], 8192);
        _ = new GpioPort(cpu, GpioPort.PortDConfig);
        var usart = new UsartPeripheral(cpu, UsartPeripheral.Usart0Config, DefaultFreq);
        cpu.WriteData(UBRR0L, 103);
        cpu.WriteData(UCSR0C, 0x46); // synchronous, 8 bits; DDRD4 clear: a slave
        cpu.WriteData(UCSR0B, RXEN);
        Assert.That(usart.WriteByte(0x41), Is.True);
        Assert.That(cpu.Mmio.Data[UCSR0A] & RXC, Is.EqualTo(RXC));
        Assert.That(usart.WriteByte(0x42), Is.True);
        Assert.That(cpu.ReadData(UDR0), Is.EqualTo(0x41));
        Assert.That(cpu.ReadData(UDR0), Is.EqualTo(0x42));
    }
}
