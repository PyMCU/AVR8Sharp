using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Statements of the ATmega328P and ATmega2560 TWI chapters that the third datasheet audit found pinned by no test: the
/// edges of the SCL stretch after 0x38 and 0x00, the reset values of TWBR and TWAMR, and the ATmega2560's vector.
/// </summary>
[TestFixture]
public class TwiAuditThirdPass : AvrTestBase
{
    const int PINC = 0x26;
    const byte SDA = 4;
    const byte SCL = 5;
    const int TWBR = 0xb8;
    const int TWSR = 0xb9;
    const int TWAR = 0xba;
    const int TWDR = 0xbb;
    const int TWCR = 0xbc;
    const int TWAMR = 0xbd;
    const int TWIE = 0x01;
    const int TWEN = 0x04;
    const int TWSTA = 0x20;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    private GpioPort _portC = null!;
    private TwiPeripheral _twi = null!;

    protected override void SetupPeripherals()
    {
        _portC = new GpioPort(Cpu, GpioPort.PortCConfig);
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
    }

    private int Status => Cpu.Mmio.Data[TWSR] & 0xf8;
    private bool TwintSet => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;
    private bool SclLine => (Cpu.Mmio.Data[PINC] & (1 << SCL)) != 0;

    private void Run(int cycles)
    {
        for (var i = 0; i < cycles; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    private void RunUntil(Func<bool> condition, int limit = 10_000)
    {
        for (var i = 0; i < limit && !condition(); i++) Run(1);
        Assert.That(condition(), Is.True, "condition not met in time");
    }

    private void BusBit(bool level)
    {
        _portC.SetPinValue(SDA, level);
        Run(4);
        _portC.SetPinValue(SCL, true);
        Run(4);
        _portC.SetPinValue(SCL, false);
        Run(4);
    }

    // The other device pulls SCL low for a while and lets go: true when the line stays low
    private bool SclStretchedAfterAClock()
    {
        _portC.SetPinValue(SCL, false);
        Run(4);
        _portC.SetPinValue(SCL, true);
        Run(4);
        return !SclLine;
    }

    // A master that loses arbitration in its first data bit (0x38), then the winner clocks until this TWI stretches SCL
    private void ArbitrationLostAndHolding()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        var falls = 0;
        _portC.AddPinInputListener(SCL, level =>
        {
            if (level) return;
            falls++;
            if (falls == 8) _portC.SetPinValue(SDA, false);
        });
        Cpu.WriteData(TWCR, TWEN);
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
        RunUntil(() => TwintSet);
        falls = 0;
        Cpu.WriteData(TWDR, 0xA4);
        Cpu.WriteData(TWCR, TWINT | TWEN);
        RunUntil(() => TwintSet);
        Cpu.WriteData(TWDR, 0x80);
        Cpu.WriteData(TWCR, TWINT | TWEN);
        RunUntil(() => TwintSet);
        Assert.That(Status, Is.EqualTo(0x38));
        var stretched = false;
        for (var clock = 0; clock < 10 && !stretched; clock++) stretched = SclStretchedAfterAClock();
        Assert.That(stretched, Is.True, "SCL held with 0x38");
    }

    // A slave receiver that sees a START inside a data byte (0x00), and stretches the next SCL low period
    private void BusErrorAndHolding()
    {
        _portC.SetPinValue(SDA, true);
        _portC.SetPinValue(SCL, true);
        Cpu.WriteData(TWAR, 0x84);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        _portC.SetPinValue(SDA, false);
        Run(4);
        _portC.SetPinValue(SCL, false);
        Run(4);
        for (var i = 0; i < 8; i++) BusBit(((0x84 << i) & 0x80) != 0);
        BusBit(true);
        Cpu.WriteData(TWCR, TWINT | TWEA | TWEN);
        BusBit(true);
        BusBit(false);
        _portC.SetPinValue(SDA, true);
        Run(4);
        _portC.SetPinValue(SCL, true);
        Run(4);
        _portC.SetPinValue(SDA, false);
        Run(4);
        Assert.That(Status, Is.EqualTo(0x00));
        Assert.That(SclStretchedAfterAClock(), Is.True, "SCL held with 0x00");
    }

    [Test(Description = "Table 22-2, 0x38, 0 0 1 X: \"2-wire Serial Bus will be released and not addressed Slave mode entered\": writing TWINT " +
                        "lets SCL go, and the next clocks of the winner are not stretched")]
    public void ArbitrationLost_TwintWriteReleasesScl()
    {
        ArbitrationLostAndHolding();

        Cpu.WriteData(TWCR, TWINT | TWEN);
        Run(1);

        Assert.Multiple(() =>
        {
            Assert.That(SclLine, Is.True);
            Assert.That(SclStretchedAfterAClock(), Is.False);
            Assert.That(Status, Is.EqualTo(0xf8));
        });
    }

    [Test(Description = "TWCR TWEN: \"If this bit is written to zero, the TWI is switched off and all TWI transmissions are terminated, " +
                        "regardless of any ongoing operation\": the SCL held after 0x38 and after 0x00 is let go")]
    public void TwenClearedReleasesTheHeldScl([Values(0x38, 0x00)] int status)
    {
        if (status == 0x38) ArbitrationLostAndHolding();
        else BusErrorAndHolding();

        Cpu.WriteData(TWCR, 0);
        Run(1);

        Assert.Multiple(() =>
        {
            Assert.That(SclLine, Is.True);
            Assert.That(TwintSet, Is.False);
            Assert.That(Status, Is.EqualTo(0xf8));
        });
    }

    [Test(Description = "Reset: TWCR \"Initial Value 0\", so after a reset the TWI no longer holds the SCL it held after 0x38 or 0x00")]
    public void ResetReleasesTheHeldScl([Values(0x38, 0x00)] int status)
    {
        if (status == 0x38) ArbitrationLostAndHolding();
        else BusErrorAndHolding();

        Cpu.Reset();

        Assert.Multiple(() =>
        {
            Assert.That(_portC.GetPinState(SCL), Is.Not.EqualTo(PinState.Low));
            Assert.That(Status, Is.EqualTo(0xf8));
        });
    }

    [Test(Description = "Power Reduction Register, PRTWI: \"the current state of the peripheral is frozen\": SCL held after 0x38 or 0x00 " +
                        "stays held while PRTWI is set, and a TWCR write is ignored")]
    public void PowerReductionKeepsTheHeldScl([Values(0x38, 0x00)] int status)
    {
        if (status == 0x38) ArbitrationLostAndHolding();
        else BusErrorAndHolding();
        _portC.SetPinValue(SCL, false);
        Run(4);

        _twi.ClockGate.PowerReduced = true;
        Cpu.WriteData(TWCR, TWINT | TWEN);
        _portC.SetPinValue(SCL, true);
        Run(4);

        Assert.Multiple(() =>
        {
            Assert.That(SclLine, Is.False);
            Assert.That(TwintSet, Is.True);
        });
    }

    [Test(Description = "TWBR \"Initial Value 0\"; TWAMR \"Initial Value 0\" (22.9.1, 22.9.6): at power-up and after a reset")]
    public void TwbrAndTwamrResetToZero()
    {
        var atStart = (Cpu.ReadData(TWBR), Cpu.ReadData(TWAMR));
        Cpu.WriteData(TWBR, 0x48);
        Cpu.WriteData(TWAMR, 0x12);

        Cpu.Reset();

        Assert.Multiple(() =>
        {
            Assert.That(atStart, Is.EqualTo(((byte)0, (byte)0)));
            Assert.That(Cpu.ReadData(TWBR), Is.EqualTo(0));
            Assert.That(Cpu.ReadData(TWAMR), Is.EqualTo(0));
        });
    }

    [Test(Description = "ATmega2560, Interrupt vectors: vector 40, program address $004E, TWI 2-wire Serial Interface")]
    public void Mega2560_TwiVectorIs0x4E()
    {
        var cpu = new AvrCpu(new ushort[0x20000], 8192);
        var twi = new TwiPeripheral(cpu, TwiPeripheral.Mega2560TwiConfig, DefaultFreq);
        twi.EventHandler = new AckAll(twi);
        cpu.WriteData(TWCR, TWINT | TWSTA | TWEN | TWIE);
        for (var i = 0; i < 100; i++)
        {
            cpu.Cycles++;
            cpu.Tick();
        }
        Assert.That((cpu.Mmio.Data[TWCR] & TWINT) != 0, Is.True);
        cpu.Mmio.Data[SREG] = 0x80;

        cpu.Tick();

        Assert.That(cpu.Pc, Is.EqualTo(0x4E));
    }

    private sealed class AckAll(TwiPeripheral twi) : ITwiEventHandler
    {
        public void Start(bool repeated) => twi.CompleteStart();
        public void Stop() => twi.CompleteStop();
        public void ConnectToSlave(byte address, bool write) => twi.CompleteConnect(true);
        public void WriteByte(byte data) => twi.CompleteWrite(true);
        public void ReadByte(bool ack) => twi.CompleteRead(0x55);
    }
}
