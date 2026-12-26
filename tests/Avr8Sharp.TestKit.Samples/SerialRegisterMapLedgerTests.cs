using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Where the presets put the SPI and the USARTs: register addresses, interrupt vectors and pins, from the register
/// descriptions, the interrupt vector tables and the alternate port functions of the ATmega328P (DS40002061B) and the
/// ATmega2560 datasheets. <c>.org</c> takes byte addresses: a vector at word W sits at byte 2 W.
/// </summary>
[TestFixture]
public class SerialRegisterMapLedgerTests
{
    private static AvrTestSimulation Board(bool mega) => mega ? new ArduinoMegaSimulation() : new ArduinoUnoSimulation();

    private static GpioPort Port(AvrTestSimulation sim, int portAddress) => sim.Cpu.GpioByPort[(ushort)portAddress];

    private static UsartPeripheral Usart(AvrTestSimulation sim, int index) => sim switch
    {
        ArduinoUnoSimulation uno => uno.Serial.Usart,
        ArduinoMegaSimulation mega => index switch
        {
            0 => mega.Serial0.Usart,
            1 => mega.Serial1.Usart,
            2 => mega.Serial2.Usart,
            _ => mega.Serial3.Usart,
        },
        _ => throw new ArgumentException(),
    };

    // Each vector named loads its own marker into r21 and stops there with interrupts off
    private static string Program(string main, params (int Word, int Marker)[] vectors)
    {
        var table = string.Join("\n", vectors.OrderBy(v => v.Word).Select(v => $@"
            .org {v.Word * 2}
            ldi r21, {v.Marker}
            rjmp halt"));
        return $@"
            jmp main
            {table}
            .org 0x200
        main:
            ldi r16, 0x08
            out 0x3E, r16
            ldi r16, 0xFF
            out 0x3D, r16
            {main}
        loop:
            rjmp loop
        halt:
            rjmp halt
        ";
    }

    [TestCase(false, 0x22, 2, 5, 3, 4, Description = "ATmega328P: SPCR 0x2C (0x4C), SPSR 0x2D (0x4D), SPDR 0x2E (0x4E), reset 0; SPI STC vector 18 at 0x0022; SS PB2, MOSI PB3, MISO PB4, SCK PB5 (Table 14-3)")]
    [TestCase(true, 0x30, 0, 1, 2, 3, Description = "ATmega2560: SPCR 0x2C (0x4C), SPSR 0x2D (0x4D), SPDR 0x2E (0x4E), reset 0; SPI STC vector 25 at 0x0030; SS PB0, SCK PB1, MOSI PB2, MISO PB3 (Alternate Functions of Port B)")]
    public void Spi_RegistersVectorAndPins(bool mega, int vectorWord, int ss, int sck, int mosi, int miso)
    {
        var sim = Board(mega);
        var ddr = (1 << ss) | (1 << sck) | (1 << mosi) | (1 << miso);
        sim.WithAsm(Program($@"
            ldi r16, {ddr}
            out 0x04, r16       ; DDRB
            ldi r16, 0xD0       ; SPIE | SPE | MSTR
            out 0x2C, r16       ; SPCR
            sei
            out 0x2E, r16       ; SPDR", (vectorWord, 1)));
        var portB = Port(sim, 0x25);
        var sckEdges = 0;
        var mosiEdges = 0;
        portB.AddListener((value, previous) =>
        {
            if (((value ^ previous) & (1 << sck)) != 0) sckEdges++;
            if (((value ^ previous) & (1 << mosi)) != 0) mosiEdges++;
        });

        sim.RunCycles(2000);

        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[0x4C], Is.EqualTo(0xD0), "OUT 0x2C wrote SPCR; MSTR still set");
            Assert.That(sim.Data[21], Is.EqualTo(1), "the SPI vector ran");
            Assert.That(sckEdges, Is.EqualTo(16), "SCK on its pin");
            Assert.That(mosiEdges, Is.GreaterThan(0), "0xD0 on MOSI");
            Assert.That(portB.GetPinState((byte)miso), Is.EqualTo(PinState.Input), "MISO an input in master mode with its DDRB bit set");
        });

        // SS as an input driven low: a mode fault
        portB.SetPinValue((byte)ss, true);
        sim.Cpu.WriteData(0x24, (byte)(ddr & ~(1 << ss)));
        portB.SetPinValue((byte)ss, false);
        Assert.That(sim.Data[0x4C] & 0x10, Is.Zero, "MSTR cleared by SS");

        sim.Reset();
        Assert.That(sim.Data[0x4C], Is.Zero, "SPCR after a reset");
        Assert.That(sim.Data[0x4D], Is.Zero, "SPSR after a reset");
    }

    [TestCase(false, 0, 0xC0, 0x24, 0x2B, 0, 1, 4, Description = "ATmega328P USART0: UCSR0A 0xC0 ... UDR0 0xC6; USART RX, UDRE, TX vectors 19, 20, 21 at 0x0024, 0x0026, 0x0028; RXD PD0, TXD PD1, XCK PD4")]
    [TestCase(true, 0, 0xC0, 0x32, 0x2E, 0, 1, 2, Description = "ATmega2560 USART0: 0xC0-0xC6; vectors 26, 27, 28 at 0x0032, 0x0034, 0x0036; RXD0 PE0, TXD0 PE1, XCK0 PE2")]
    [TestCase(true, 1, 0xC8, 0x48, 0x2B, 2, 3, 5, Description = "ATmega2560 USART1: 0xC8-0xCE; vectors 37, 38, 39 at 0x0048, 0x004A, 0x004C; RXD1 PD2, TXD1 PD3, XCK1 PD5")]
    [TestCase(true, 2, 0xD0, 0x66, 0x102, 0, 1, 2, Description = "ATmega2560 USART2: 0xD0-0xD6; vectors 52, 53, 54 at 0x0066, 0x0068, 0x006A; RXD2 PH0, TXD2 PH1, XCK2 PH2")]
    [TestCase(true, 3, 0x130, 0x6C, 0x105, 0, 1, 2, Description = "ATmega2560 USART3: 0x130-0x136; vectors 55, 56, 57 at 0x006C, 0x006E, 0x0070; RXD3 PJ0, TXD3 PJ1, XCK3 PJ2")]
    public void Usart_RegistersVectorsAndPins(bool mega, int index, int ucsra, int rxVector, int portAddress, int rxd, int txd, int xck)
    {
        int ucsrb = ucsra + 1, ucsrc = ucsra + 2, ubrrl = ucsra + 4, udr = ucsra + 6;
        AvrTestSimulation Start()
        {
            var sim = Board(mega);
            sim.WithAsm(Program("sei", (rxVector, 1), (rxVector + 2, 2), (rxVector + 4, 3)));
            sim.RunCycles(100);
            return sim;
        }

        // RX complete
        var a = Start();
        a.Cpu.WriteData((ushort)ucsrb, 0x90); // RXCIE | RXEN
        Assert.That(Usart(a, index).WriteByte(0x41, immediate: true), Is.True);
        a.RunCycles(100);
        Assert.That(a.Data[21], Is.EqualTo(1), "RX complete vector");
        Assert.That(a.Cpu.ReadData((ushort)udr), Is.EqualTo(0x41), "UDRn read");

        // Data register empty: UDRE is set after reset
        var b = Start();
        b.Cpu.WriteData((ushort)ucsrb, 0x20); // UDRIE
        b.RunCycles(100);
        Assert.That(b.Data[21], Is.EqualTo(2), "UDRE vector");

        // TX complete, and TXD driven by the transmitter
        var c = Start();
        var port = Port(c, portAddress);
        c.Cpu.WriteData((ushort)ubrrl, 0);
        c.Cpu.WriteData((ushort)ucsrb, 0x48); // TXCIE | TXEN
        Assert.That(port.GetPinState((byte)txd), Is.EqualTo(PinState.High), "TXD an output idling high");
        var txdEdges = 0;
        port.AddListener((value, previous) => { if (((value ^ previous) & (1 << txd)) != 0) txdEdges++; });
        c.Cpu.WriteData((ushort)udr, 0x55);
        c.RunCycles(400);
        Assert.That(c.Data[21], Is.EqualTo(3), "TX complete vector");
        Assert.That(txdEdges, Is.EqualTo(10), "0x55 framed on TXD: start, eight alternating bits, stop");

        // RXD an input with its DDR bit set; XCK an output carrying the clock in synchronous master mode
        var d = Start();
        var portD = Port(d, portAddress);
        d.Cpu.WriteData((ushort)(portAddress - 1), (byte)((1 << rxd) | (1 << xck)));
        d.Cpu.WriteData((ushort)ucsrb, 0x10); // RXEN
        Assert.That(portD.GetPinState((byte)rxd), Is.EqualTo(PinState.Input), "RXD an input");
        var xckEdges = 0;
        portD.AddListener((value, previous) => { if (((value ^ previous) & (1 << xck)) != 0) xckEdges++; });
        d.Cpu.WriteData((ushort)ubrrl, 3);
        d.Cpu.WriteData((ushort)ucsrc, 0x46); // synchronous, 8 bits
        d.RunCycles(80);
        Assert.That(xckEdges, Is.EqualTo(20), "XCK toggles every UBRR + 1 = 4 cycles");
    }
}
