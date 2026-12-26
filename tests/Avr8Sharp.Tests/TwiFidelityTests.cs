using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

// Behaviour taken from the status tables and register descriptions of the ATmega328P datasheet
[TestFixture]
public class TwiFidelity : AvrTestBase
{
    const int FREQ_16MHZ = 16_000_000;
    const int TWI_VECTOR = 0x30;

    const int TWSR = 0xb9;
    const int TWAR = 0xba;
    const int TWDR = 0xbb;
    const int TWCR = 0xbc;

    const int TWIE = 0x01;
    const int TWEN = 0x04;
    const int TWWC = 0x08;
    const int TWSTO = 0x10;
    const int TWSTA = 0x20;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    private TwiPeripheral _twi = null!;
    private Handler _handler = null!;

    // Records every bus event; completes it at once unless Hold is set
    private sealed class Handler(Func<TwiPeripheral> twi) : ITwiEventHandler
    {
        public readonly List<string> Events = new();
        public bool Hold;
        public bool Ack = true;
        public Action? OnConnect;

        public void Start(bool repeated) { Events.Add(repeated ? "Sr" : "S"); if (!Hold) twi().CompleteStart(); }
        public void Stop() { Events.Add("P"); if (!Hold) twi().CompleteStop(); }
        public void ConnectToSlave(byte address, bool write)
        {
            Events.Add($"A{address:X2}{(write ? "W" : "R")}");
            if (OnConnect != null) OnConnect();
            else if (!Hold) twi().CompleteConnect(Ack);
        }
        public void WriteByte(byte data) { Events.Add($"D{data:X2}"); if (!Hold) twi().CompleteWrite(Ack); }
        public void ReadByte(bool ack) { Events.Add("R"); if (!Hold) twi().CompleteRead(0x66); }
    }

    protected override void SetupPeripherals()
    {
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, FREQ_16MHZ);
        _handler = new Handler(() => _twi);
        _twi.EventHandler = _handler;
    }

    private bool TwintSet => (Cpu.ReadData(TWCR) & TWINT) != 0;
    // TWSR as it holds the status: a CPU read sees it from the cycle after TWINT ("In the next clock cycle, the TWI Status
    // Register (TWSR) is updated", Control Unit), and these tests read it in the cycle the host's event raised TWINT
    private int Status => Cpu.Mmio.Data[TWSR] & 0xf8;

    private void Run(int cycles)
    {
        for (var i = 0; i < cycles; i++)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    // Writes TWCR and lets the event take its wire time (TWBR = 0: a byte is 144 cycles)
    private void Step(int twcr)
    {
        Cpu.WriteData(TWCR, (byte)twcr);
        Run(200);
    }

    private void StartAndAddress(byte slaW)
    {
        Step(TWINT | TWSTA | TWEN);
        Cpu.WriteData(TWDR, slaW);
        Step(TWINT | TWEN);
    }

    // Fix 1

    [Test(Description = "TWSR: a firmware write of zero leaves the status at 0xF8, so the next START reads 0x08")]
    public void TwsrStatusBitsAreReadOnly()
    {
        Cpu.WriteData(TWSR, 0);
        var afterWrite = Cpu.Mmio.Data[TWSR];
        Step(TWINT | TWSTA | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(afterWrite, Is.EqualTo(0xf8));
            Assert.That(_handler.Events, Is.EqualTo(new[] { "S" }), "a START, not a repeated one");
            Assert.That(Status, Is.EqualTo(0x08));
        });
    }

    [Test(Description = "TWSR: the prescaler bits are still written")]
    public void TwsrPrescalerBitsAreWritable()
    {
        Cpu.WriteData(TWSR, 0x03);

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Mmio.Data[TWSR], Is.EqualTo(0xfb));
            Assert.That(_twi.Prescaler, Is.EqualTo(64));
        });
    }

    // Fix 2

    [Test(Description = "TWEN cleared with an event in flight: no TWINT, status 0xF8, and the next START after re-enabling is dispatched")]
    public void DisablingTwenEndsTheEventInFlight()
    {
        _handler.Hold = true;
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN | TWIE | TWEA);
        Run(1);

        // Wire's twi_handleTimeout(reset): twi_disable, then twi_init
        Cpu.WriteData(TWCR, (byte)(Cpu.ReadData(TWCR) & ~(TWEN | TWIE | TWEA)));
        var statusWhileOff = Status;
        Cpu.WriteData(TWCR, TWEN | TWIE | TWEA);
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN | TWIE | TWEA);
        Run(1);

        _twi.CompleteStart(); // the late completion of the START that was cut short
        Run(200);
        var twintAfterLate = TwintSet;
        _twi.CompleteStart(); // the START dispatched after re-enabling
        Run(200);

        Assert.Multiple(() =>
        {
            Assert.That(statusWhileOff, Is.EqualTo(0xf8));
            Assert.That(_handler.Events, Is.EqualTo(new[] { "S", "S" }));
            Assert.That(twintAfterLate, Is.False, "the late completion is ignored");
            Assert.That(TwintSet, Is.True);
            Assert.That(Status, Is.EqualTo(0x08));
        });
    }

    [Test(Description = "TWEN cleared while a completion waits for its wire time: TWINT is never raised")]
    public void DisablingTwenDropsTheDeferredCompletion()
    {
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
        Run(5); // completed by the handler, held until the 16-cycle wire time has passed

        Cpu.WriteData(TWCR, 0);
        Run(200);

        Assert.Multiple(() =>
        {
            Assert.That(TwintSet, Is.False);
            Assert.That(Status, Is.EqualTo(0xf8));
        });
    }

    [Test(Description = "TWEN cleared while TWINT is set: TWINT goes with the status, since 0xF8 reads with TWINT = 0")]
    public void DisablingTwenClearsAPendingStatus()
    {
        Step(TWINT | TWSTA | TWEN | TWIE);
        Cpu.WriteData(TWCR, 0);

        Assert.Multiple(() =>
        {
            Assert.That(TwintSet, Is.False);
            Assert.That(Status, Is.EqualTo(0xf8));
        });
    }

    // Fix 3

    [Test(Description = "Master transmitter: after SLA+W NOT ACK (0x20) a loaded data byte is sent and gives 0x30")]
    public void DataAfterAddressNack()
    {
        _handler.Ack = false;
        StartAndAddress(0x44);
        var afterAddress = Status;

        Cpu.WriteData(TWDR, 0x55);
        Step(TWINT | TWEN);
        var afterFirst = Status;
        Cpu.WriteData(TWDR, 0x56);
        Step(TWINT | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(afterAddress, Is.EqualTo(0x20));
            Assert.That(afterFirst, Is.EqualTo(0x30));
            Assert.That(Status, Is.EqualTo(0x30), "data after data NOT ACK (0x30) is sent too");
            Assert.That(_handler.Events, Is.EqualTo(new[] { "S", "A22W", "D55", "D56" }));
            Assert.That(TwintSet, Is.True);
        });
    }

    [Test(Description = "Master transmitter: after data NOT ACK (0x30) the next byte can be acknowledged (0x28)")]
    public void DataAfterDataNackCanBeAcknowledged()
    {
        StartAndAddress(0x44);
        _handler.Ack = false;
        Cpu.WriteData(TWDR, 0x55);
        Step(TWINT | TWEN);
        _handler.Ack = true;
        Cpu.WriteData(TWDR, 0x56);
        Step(TWINT | TWEN);

        Assert.That(Status, Is.EqualTo(0x28));
    }

    [Test(Description = "Master receiver: after SLA+R NOT ACK (0x48) only START or STOP are allowed, so a plain TWINT write sends nothing")]
    public void NoReadAfterAddressNack()
    {
        _handler.Ack = false;
        StartAndAddress(0xa1);
        Step(TWINT | TWEN | TWEA);

        Assert.Multiple(() =>
        {
            Assert.That(_handler.Events, Is.EqualTo(new[] { "S", "A50R" }));
            // "At all other times, the TWSR contains a special status code indicating that no relevant status
            // information is available" (Control Unit): TWINT was written, nothing followed
            Assert.That(Status, Is.EqualTo(0xf8));
        });
    }

    // Fix 4

    [Test(Description = "TWSTA and TWSTO together: a STOP followed by a START, which then reads 0x08")]
    public void StopFollowedByStart()
    {
        StartAndAddress(0x44);
        Cpu.WriteData(TWDR, 0x55);
        Step(TWINT | TWEN);

        Step(TWINT | TWSTA | TWSTO | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(_handler.Events, Is.EqualTo(new[] { "S", "A22W", "D55", "P", "S" }));
            Assert.That(Status, Is.EqualTo(0x08));
            Assert.That(TwintSet, Is.True);
            Assert.That(Cpu.ReadData(TWCR) & TWSTO, Is.Zero, "TWSTO Flag will be reset");
        });
    }

    // Fix 5

    [Test(Description = "TWWC: a TWDR write while TWINT is low is ignored and sets TWWC; a write with TWINT high clears it")]
    public void WriteCollision()
    {
        Cpu.WriteData(TWDR, 0x11); // before the first interrupt: TWINT is low
        var twdrBefore = Cpu.ReadData(TWDR);
        var collisionBefore = Cpu.ReadData(TWCR) & TWWC;

        Step(TWINT | TWSTA | TWEN);
        Cpu.WriteData(TWDR, 0x44);
        var twdrWithTwint = Cpu.ReadData(TWDR);
        var collisionWithTwint = Cpu.ReadData(TWCR) & TWWC;

        Cpu.WriteData(TWCR, TWINT | TWEN);
        Run(10); // the address is on the wire
        Cpu.WriteData(TWDR, 0x55);
        var twdrInFlight = Cpu.ReadData(TWDR);
        var collisionInFlight = Cpu.ReadData(TWCR) & TWWC;

        Assert.Multiple(() =>
        {
            Assert.That(twdrBefore, Is.EqualTo(0xff), "the reset value stays");
            Assert.That(collisionBefore, Is.EqualTo(TWWC));
            Assert.That(twdrWithTwint, Is.EqualTo(0x44));
            Assert.That(collisionWithTwint, Is.Zero, "cleared by writing TWDR when TWINT is high");
            Assert.That(twdrInFlight, Is.EqualTo(0x44));
            Assert.That(collisionInFlight, Is.EqualTo(TWWC));
        });
    }

    [Test(Description = "TWWC is read-only in TWCR")]
    public void WriteCollisionFlagIsNotWritable()
    {
        Cpu.WriteData(TWCR, TWWC | TWEN);

        Assert.That(Cpu.ReadData(TWCR) & TWWC, Is.Zero);
    }

    // Fix 6

    [Test(Description = "STOP as a master: TWSTO clears once it is sent, TWINT stays clear and no interrupt is taken")]
    public void StopDoesNotSetTwint()
    {
        StartAndAddress(0x44);
        Cpu.Mmio.Data[SREG] = 0x80;
        Cpu.WriteData(TWCR, TWINT | TWSTO | TWEN | TWIE);
        var twstoWhileSending = Cpu.ReadData(TWCR) & TWSTO;
        Run(200);

        Assert.Multiple(() =>
        {
            Assert.That(twstoWhileSending, Is.EqualTo(TWSTO));
            Assert.That(Cpu.ReadData(TWCR) & TWSTO, Is.Zero);
            Assert.That(TwintSet, Is.False);
            Assert.That(Status, Is.EqualTo(0xf8));
            Assert.That(Cpu.Pc, Is.Not.EqualTo(TWI_VECTOR));
        });
    }

    // Fix 7

    [Test(Description = "TWINT stays set when the vector is taken; writing one to it withdraws the request")]
    public void TwintIsNotClearedByTheVector()
    {
        Cpu.Mmio.Data[TWAR] = 0x42 << 1;
        Cpu.WriteData(TWCR, TWEN | TWEA | TWIE);
        Cpu.Mmio.Data[SREG] = 0x80;
        _twi.SimulateIncomingAddress(0x42, isWrite: true);
        Cpu.Tick();
        var pcAfterVector = Cpu.Pc;
        var twintAfterVector = TwintSet;
        var stretchedAfterVector = _twi.IsClockStretched;

        Cpu.WriteData(TWCR, TWINT | TWEN | TWEA | TWIE); // what the ISR does
        Cpu.Pc = 0;
        Cpu.Mmio.Data[SREG] = 0x80;
        Cpu.Tick();

        Assert.Multiple(() =>
        {
            Assert.That(pcAfterVector, Is.EqualTo(TWI_VECTOR));
            Assert.That(twintAfterVector, Is.True);
            Assert.That(stretchedAfterVector, Is.True, "SCL is held until the firmware writes TWINT");
            Assert.That(TwintSet, Is.False);
            Assert.That(_twi.IsClockStretched, Is.False);
            Assert.That(Cpu.Pc, Is.Zero, "no request is left");
        });
    }

    [Test(Description = "TWINT is a level: enabling TWIE with TWINT set requests the interrupt again")]
    public void TwintRequestsWhileHigh()
    {
        Step(TWINT | TWSTA | TWEN);
        Cpu.Mmio.Data[SREG] = 0x80;
        Cpu.WriteData(TWCR, TWEN | TWIE);
        Cpu.Tick();

        Assert.That(Cpu.Pc, Is.EqualTo(TWI_VECTOR));
    }

    // Fix 8

    [Test(Description = "Reset values: TWAR 0xFE, TWDR 0xFF, TWCR 0x00, TWSR 0xF8, after construction and after a reset")]
    public void ResetValues()
    {
        var atConstruction = (Cpu.ReadData(TWAR), Cpu.ReadData(TWDR), Cpu.ReadData(TWCR), Cpu.Mmio.Data[TWSR]);
        Cpu.Mmio.Data[TWAR] = 0x84;
        Step(TWINT | TWSTA | TWEN);
        byte? announced = null;
        _twi.SlaveAddressChanged += address => announced = address;
        Cpu.Reset();

        Assert.Multiple(() =>
        {
            Assert.That(atConstruction, Is.EqualTo(((byte)0xfe, (byte)0xff, (byte)0x00, (byte)0xf8)));
            Assert.That(Cpu.ReadData(TWAR), Is.EqualTo(0xfe));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0xff));
            Assert.That(_twi.SlaveAddress, Is.EqualTo(0x7f));
            Assert.That(announced, Is.EqualTo(0x7f));
        });
    }

    [Test(Description = "A slave that never wrote TWAR answers its reset address 0x7F, and neither address 0 nor the START byte")]
    public void ResetAddressIsAnswered()
    {
        Cpu.WriteData(TWCR, TWEN | TWEA);

        var generalCall = _twi.SimulateIncomingAddress(0x00, isWrite: true);
        var startByte = _twi.SimulateIncomingAddress(0x00, isWrite: false);
        var own = _twi.SimulateIncomingAddress(0x7f, isWrite: true);

        Assert.Multiple(() =>
        {
            Assert.That(generalCall, Is.False);
            Assert.That(startByte, Is.False);
            Assert.That(own, Is.True);
        });
    }

    // "The Address Match unit checks if received address bytes match the seven-bit address in the TWI Address Register
    // (TWAR). If ... TWGCE ... is written to one, all incoming address bits will also be compared against the General
    // Call address" (Address Match Unit): the general call needs TWGCE, the own address compare does not exclude 0
    [TestCase(0x02, false, 0xf8, Description = "Address 0 with TWAR = 0x02 (own address 1) and TWGCE clear: not acknowledged")]
    [TestCase(0x03, true, 0x70, Description = "Address 0 with TWGCE set: the general call, 0x70")]
    [TestCase(0x00, true, 0x60, Description = "Address 0 with TWAR = 0x00 and TWGCE clear: it matches the own address, 0x60")]
    public void AddressZero(int twar, bool acked, int status)
    {
        Cpu.WriteData(TWAR, (byte)twar);
        Cpu.WriteData(TWCR, TWEN | TWEA);
        var result = _twi.SimulateIncomingAddress(0x00, isWrite: true);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(acked));
            Assert.That(Status, Is.EqualTo(status));
        });
    }

    // Fix 9

    [Test(Description = "Arbitration lost in SLA+W: 0x38; clearing TWINT releases the bus, and a later START is a START")]
    public void ArbitrationLostAsMaster()
    {
        _handler.OnConnect = () => _twi.CompleteArbitrationLost();
        StartAndAddress(0x44);
        var lost = Status;
        Step(TWINT | TWEN);
        var released = Status;
        Step(TWINT | TWSTA | TWEN);

        Assert.Multiple(() =>
        {
            Assert.That(lost, Is.EqualTo(0x38));
            Assert.That(released, Is.EqualTo(0xf8));
            Assert.That(_handler.Events, Is.EqualTo(new[] { "S", "A22W", "S" }));
            Assert.That(Status, Is.EqualTo(0x08));
        });
    }

    [TestCase(0x42, true, 0x68, TestName = "ArbitrationLostAndAddressed(own SLA+W gives 0x68)")]
    [TestCase(0x00, true, 0x78, TestName = "ArbitrationLostAndAddressed(general call gives 0x78)")]
    [TestCase(0x42, false, 0xb0, TestName = "ArbitrationLostAndAddressed(own SLA+R gives 0xB0)")]
    [TestCase(0x43, true, 0x38, TestName = "ArbitrationLostAndAddressed(another address gives 0x38)")]
    public void ArbitrationLostAndAddressed(int winnerAddress, bool isWrite, int expected)
    {
        Cpu.WriteData(TWAR, (0x42 << 1) | 0x01);
        var addressed = false;
        _handler.OnConnect = () => addressed = _twi.CompleteArbitrationLost((byte)winnerAddress, isWrite);
        Step(TWINT | TWSTA | TWEN | TWEA);
        Cpu.WriteData(TWDR, 0x44);
        Step(TWINT | TWEN | TWEA);

        Assert.Multiple(() =>
        {
            Assert.That(Status, Is.EqualTo(expected));
            Assert.That(addressed, Is.EqualTo(expected != 0x38));
            Assert.That(TwintSet, Is.True);
        });
    }

    [Test(Description = "Arbitration lost and addressed as a receiver: the transfer goes on as a slave (0x68, then 0x80)")]
    public void ArbitrationLostThenSlaveReceives()
    {
        Cpu.WriteData(TWAR, 0x42 << 1);
        _handler.OnConnect = () => _twi.CompleteArbitrationLost(0x42, true);
        Step(TWINT | TWSTA | TWEN | TWEA);
        Cpu.WriteData(TWDR, 0x44);
        Step(TWINT | TWEN | TWEA);
        Cpu.WriteData(TWCR, TWINT | TWEN | TWEA);

        var acked = _twi.SimulateIncomingData(0x5a);

        Assert.Multiple(() =>
        {
            Assert.That(acked, Is.True);
            Assert.That(Status, Is.EqualTo(0x80));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x5a));
        });
    }

    [Test(Description = "Bus error: 0x00 with TWINT; TWSTO and TWINT recover with no STOP on the bus, TWSTO clears and the status reads 0xF8")]
    public void BusErrorAndRecovery()
    {
        Cpu.Mmio.Data[TWAR] = 0x42 << 1;
        Cpu.WriteData(TWCR, TWEN | TWEA);
        _twi.SimulateIncomingAddress(0x42, isWrite: true);
        Cpu.WriteData(TWCR, TWINT | TWEN | TWEA);

        _twi.SimulateBusError();
        var error = Status;
        var twintOnError = TwintSet;
        Step(TWINT | TWSTO | TWEN | TWEA); // what Wire's twi_stop writes

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.EqualTo(0x00));
            Assert.That(twintOnError, Is.True);
            Assert.That(_handler.Events, Is.Empty, "no STOP condition is sent on the bus");
            Assert.That(Cpu.ReadData(TWCR) & TWSTO, Is.Zero);
            Assert.That(TwintSet, Is.False);
            Assert.That(Status, Is.EqualTo(0xf8));
            Assert.That(_twi.SimulateIncomingData(0x01), Is.False, "the slave transfer is over");
        });
    }

    [Test(Description = "Bus error during a master event: the event's late completion is ignored")]
    public void BusErrorEndsTheMasterEvent()
    {
        _handler.Hold = true;
        Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
        Run(1);

        _twi.SimulateBusError();
        _twi.CompleteStart();
        Run(200);

        Assert.That(Status, Is.EqualTo(0x00));
    }
}
