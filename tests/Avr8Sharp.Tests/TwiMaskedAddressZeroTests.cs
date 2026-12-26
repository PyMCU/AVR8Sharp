using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;
using Chip = Avr8Sharp.Tests.TwiStatusTablesPins.Chip;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P 22.5.4 Address Match Unit: "The Address Match unit checks if received address bytes match the seven-bit address in
/// the TWI Address Register (TWAR). If the TWI General Call Recognition Enable (TWGCE) bit in the TWAR is written to one, all
/// incoming address bits will also be compared against the General Call address." 22.9.6 TWAMR: "If the mask bit is set to one
/// then the address match logic ignores the compare between the incoming address bit and the corresponding bit in TWAR", with
/// Figure 22-22 drawing the match as the AND of the seven bit comparators. The own-address compare is made for every incoming
/// address, the general call compare "also" with TWGCE: an incoming 0000 000 that equals TWA under the mask is the own address.
/// ATmega2560 24.5.4 and 24.9.6 say the same. Fifth datasheet audit.
/// </summary>
[TestFixture]
public class TwiMaskedAddressZero : AvrTestBase
{
    const int TWSR = 0xb9;
    const int TWAR = 0xba;
    const int TWCR = 0xbc;
    const int TWAMR = 0xbd;
    const int TWEN = 0x04;
    const int TWSTA = 0x20;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    private TwiPeripheral _twi = null!;

    protected override void SetupPeripherals()
    {
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
    }

    [Test(Description = "22.9.6 TWAMR: \"If the mask bit is set to one then the address match logic ignores the compare between the incoming " +
                        "address bit and the corresponding bit in TWAR\"; 22.5.4: the general call is compared \"also\", with TWGCE. TWAR 0x02 " +
                        "(address 1, TWGCE clear), TWAMR 0x02 (bit 0 masked): 0000 000 + W matches the own address, ACK and 0x60 (Table 22-4, " +
                        "\"Own SLA+W has been received; ACK has been returned\")")]
    public void MaskedOwnAddressMatchesZero_BytePath()
    {
        Cpu.WriteData(TWAR, 0x02);
        Cpu.WriteData(TWAMR, 0x02);
        Cpu.WriteData(TWCR, TWEN | TWEA);

        var acked = _twi.SimulateIncomingAddress(0x00, isWrite: true);

        Assert.Multiple(() =>
        {
            Assert.That(acked, Is.True, "address 0 equals TWA under the mask");
            Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0x60));
            Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo(TWINT));
        });
    }

    [Test(Description = "ATmega2560 24.9.6 TWAMR and 24.5.4, the same sentences: TWAR 0x02, TWAMR 0x02, TWGCE clear, 0000 000 + W gives 0x60")]
    public void Mega2560_MaskedOwnAddressMatchesZero_BytePath()
    {
        var cpu = new AvrCpu(new ushort[0x100], 8192);
        var twi = new TwiPeripheral(cpu, TwiPeripheral.Mega2560TwiConfig, DefaultFreq);
        cpu.WriteData(TWAR, 0x02);
        cpu.WriteData(TWAMR, 0x02);
        cpu.WriteData(TWCR, TWEN | TWEA);

        var acked = twi.SimulateIncomingAddress(0x00, isWrite: true);

        Assert.Multiple(() =>
        {
            Assert.That(acked, Is.True);
            Assert.That(cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0x60));
        });
    }

    [Test(Description = "22.9.6 TWAMR on SDA and SCL: a master's SLA+W 0x00 on the pins to a slave with TWAR 0x02, TWAMR 0x02, TWGCE clear: " +
                        "the slave acknowledges (the master reads 0x18) and raises 0x60")]
    public void MaskedOwnAddressMatchesZero_Pins()
    {
        var bus = new TwiPins.Bus();
        var m = new Chip();
        var s = new Chip(0x02, TWEN | TWEA);
        s.Cpu.WriteData(TWAMR, 0x02);
        bus.Attach(m.PortC, 4, 5);
        bus.Attach(s.PortC, 4, 5);
        var chips = new[] { m, s };
        void Until(Func<bool> condition)
        {
            for (var i = 0; i < 20_000 && !condition(); i++)
            {
                foreach (var c in chips) c.Cpu.Cycles++;
                foreach (var c in chips) c.Cpu.Tick();
            }
            Assert.That(condition(), Is.True, "condition not met in time");
        }

        m.W(TWINT | TWSTA | TWEN);
        Until(() => m.Twint);
        m.Twdr = 0x00;
        m.W(TWINT | TWEN);
        Until(() => m.Twint);

        Assert.Multiple(() =>
        {
            Assert.That(m.Status, Is.EqualTo(0x18), "SLA+W acknowledged");
            Assert.That((s.Twint, s.Status), Is.EqualTo((true, 0x60)));
        });
    }

    [Test(Description = "Address 0 + R matching the masked own address (TWAR = 0x02, TWAMR = 0x02): own SLA+R, 0xA8, by the same two sentences")]
    public void MaskedOwnAddressMatchesZeroRead_BytePath()
    {
        Cpu.WriteData(TWAR, 0x02);
        Cpu.WriteData(TWAMR, 0x02);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        Assert.That(_twi.SimulateIncomingAddress(0x00, isWrite: false), Is.True);
        Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0xA8));
    }

    [Test(Description = "TWGCE set and the masked own address matching 0 as well: the general call, 0x70 (a choice: the general call has a status of its own, which says what came)")]
    public void MaskedOwnAddressAndGeneralCall_GeneralCall()
    {
        Cpu.WriteData(TWAR, 0x03);
        Cpu.WriteData(TWAMR, 0x02);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        Assert.That(_twi.SimulateIncomingAddress(0x00, isWrite: true), Is.True);
        Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0x70));
    }

    // "addressed by its own slave address (or the general call address if enabled) followed by the data direction bit. If
    // the direction bit is "1" (read), the TWI will operate in ST mode" (Slave Transmitter Mode), with the status Table
    // 22-5 has for an SLA+R received
    [Test(Description = "Address 0 + R with TWGCE set and no own-address match: acknowledged, ST mode, 0xA8")]
    public void GeneralCallRead_SlaveTransmitter()
    {
        Cpu.WriteData(TWAR, 0x05);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        Assert.That(_twi.SimulateIncomingAddress(0x00, isWrite: false), Is.True);
        Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0xA8));
        Assert.That(_twi.ReadSlaveTransmitByte(), Is.EqualTo(0x01), "TWDR holds the address byte until the firmware loads its own");
    }

    [Test(Description = "Address 0 + R with TWGCE clear and no own-address match: not answered")]
    public void GeneralCallRead_TwgceClear_NotAnswered()
    {
        Cpu.WriteData(TWAR, 0x04);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        Assert.That(_twi.SimulateIncomingAddress(0x00, isWrite: false), Is.False);
        Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0xf8));
    }

    [TestCase(false, Description = "ATmega328P, on the pins: SDA pulled low in the ACK of 0000 000 + R, 0xA8")]
    [TestCase(true, Description = "ATmega2560, on the pins: the same")]
    public void GeneralCallRead_Pins(bool mega)
    {
        var cpu = new AVR8Sharp.Core.Cpu(new ushort[0x100], 8192);
        var port = new GpioPort(cpu, mega ? GpioPort.Mega2560PortDConfig : GpioPort.PortCConfig);
        _ = new TwiPeripheral(cpu, mega ? TwiPeripheral.Mega2560TwiConfig : TwiPeripheral.TwiConfig, DefaultFreq);
        var (sda, scl, pin) = mega ? ((byte)1, (byte)0, 0x29) : ((byte)4, (byte)5, 0x26);
        void Set(byte p, bool level) { port.SetPinValue(p, level); for (var i = 0; i < 4; i++) { cpu.Cycles++; cpu.Tick(); } }
        bool Bit(bool level) { Set(sda, level); Set(scl, true); var read = (cpu.Mmio.Data[pin] & (1 << sda)) != 0; Set(scl, false); return read; }
        Set(sda, true);
        Set(scl, true);
        cpu.WriteData(TWAR, 0x05);
        cpu.WriteData(TWCR, TWEN | TWEA);
        Set(sda, false); // START
        Set(scl, false);
        for (var i = 7; i >= 0; i--) Bit(((0x01 >> i) & 1) != 0);
        var acked = !Bit(true);
        Assert.Multiple(() =>
        {
            Assert.That(acked, Is.True);
            Assert.That(cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0xA8));
        });
    }

    [Test(Description = "Asleep (clkI/O stopped), the address match on the bus clock acknowledges 0000 000 + R with TWGCE set and wakes the chip with 0xA8")]
    public void GeneralCallRead_Asleep()
    {
        var port = new GpioPort(Cpu, GpioPort.PortCConfig);
        var twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
        void Set(byte p, bool level) { port.SetPinValue(p, level); for (var i = 0; i < 4; i++) { Cpu.Cycles++; Cpu.Tick(); } }
        bool Bit(bool level) { Set(4, level); Set(5, true); var read = (Cpu.Mmio.Data[0x26] & (1 << 4)) != 0; Set(5, false); return read; }
        Set(4, true);
        Set(5, true);
        Cpu.WriteData(TWAR, 0x05);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        twi.ClockGate.SetStoppedBySleep(true);
        Set(4, false);
        Set(5, false);
        for (var i = 7; i >= 0; i--) Bit(((0x01 >> i) & 1) != 0);
        Assert.That(!Bit(true), Is.True, "acknowledged");
        Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0xA8));
    }

    [Test(Description = "A master that loses arbitration to 0000 000 + R with TWGCE set: 0xB0, arbitration lost, own SLA+R received")]
    public void GeneralCallRead_AfterLostArbitration()
    {
        Cpu.WriteData(TWAR, 0x05);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        var handler = new LosingMaster(_twi);
        _twi.EventHandler = handler;
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN | TWEA);
        for (var i = 0; i < 200 && (Cpu.Mmio.Data[TWCR] & TWINT) == 0; i++) { Cpu.Cycles++; Cpu.Tick(); }
        Cpu.WriteData(0xbb, 0xA4);
        Cpu.WriteData(TWCR, TWINT | TWEN | TWEA);
        for (var i = 0; i < 2000 && (Cpu.Mmio.Data[TWCR] & TWINT) == 0; i++) { Cpu.Cycles++; Cpu.Tick(); }
        Assert.That(handler.Addressed, Is.True);
        Assert.That(Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo(0xB0));
    }

    private sealed class LosingMaster(TwiPeripheral twi) : ITwiEventHandler
    {
        public bool Addressed;
        public void Start(bool repeated) => twi.CompleteStart();
        public void Stop() => twi.CompleteStop();
        public void ConnectToSlave(byte address, bool write) => Addressed = twi.CompleteArbitrationLost(0x00, isWrite: false);
        public void WriteByte(byte data) => twi.CompleteWrite(true);
        public void ReadByte(bool ack) => twi.CompleteRead(0xff);
    }
}
