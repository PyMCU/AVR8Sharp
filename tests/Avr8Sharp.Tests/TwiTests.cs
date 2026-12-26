using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using Moq;

namespace Avr8Sharp.Tests;

[TestFixture]
public class Twi : AvrTestBase
{
    const int FREQ_16MHZ = 16_000_000;

    // CPU registers
    const int R16 = 16;
    const int R17 = 17;
    const int SREG = 95;

    // TWI Registers
    const int TWBR = 0xb8;
    const int TWSR = 0xb9;
    const int TWDR = 0xbb;
    const int TWCR = 0xbc;

    // Register bit names
    const int TWIE = 1;
    const int TWEN = 4;
    const int TWSTO = 0x10;
    const int TWSTA = 0x20;
    const int TWEA = 0x40;
    const int TWINT = 0x80;

    private TwiPeripheral _twi;

    protected override void SetupPeripherals()
    {
        _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, FREQ_16MHZ);
    }

    [Test]
    public void ShouldCalculateSclFrequencyFromTwbr()
    {
        Cpu.WriteData(TWBR, 0x48);
        Cpu.WriteData(TWSR, 0); // prescaler: 1

        Assert.That(_twi.SclFrequency, Is.EqualTo(100_000));
    }

    [Test]
    public void ShouldCalculateSclFrequencyUsingPrescaler()
    {
        Cpu.WriteData(TWBR, 0x03);
        Cpu.WriteData(TWSR, 0x01); // prescaler: 4

        Assert.That(_twi.SclFrequency, Is.EqualTo(400_000));
    }

    [Test]
    public void ShouldTriggerInterruptWhenTwintIsSet()
    {
        Cpu.WriteData(TWCR, TWIE);
        Cpu.Mmio.Data[SREG] = 0x80; // SREG: I-------

        _twi.CompleteStart(); // This will set the TWINT flag

        Cpu.Tick();

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Pc, Is.EqualTo(0x30)); // 2-wire Serial Interface Vector
            Assert.That(Cpu.Cycles, Is.EqualTo(4)); // 4 cycles from DoInterrupt (interrupt response, excludes the interrupted instruction)
            // "this flag is not automatically cleared by hardware when executing the interrupt routine"
            Assert.That(Cpu.ReadData(TWCR) & TWINT, Is.EqualTo(TWINT));
        });
    }

    [TestFixture]
    public class MasterMode : AvrTestBase
    {
        private TwiPeripheral _twi;
        private Mock<ITwiEventHandler> _mockTwiEventHandler;

        protected override void SetupPeripherals()
        {
            _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, FREQ_16MHZ);

            _mockTwiEventHandler = new Mock<ITwiEventHandler>();

            _mockTwiEventHandler
                .Setup(t => t.Start(It.IsAny<bool>()))
                .Callback<bool>(_ => _twi.CompleteStart());

            _mockTwiEventHandler
                .Setup(m => m.Start(It.IsAny<bool>()))
                .Callback<bool>(_ => _twi.CompleteStart());

            _mockTwiEventHandler
                .Setup(m => m.Stop())
                .Callback(() => _twi.CompleteStop());

            _mockTwiEventHandler
                .Setup(m => m.ConnectToSlave(It.IsAny<byte>(), It.IsAny<bool>()))
                .Callback<byte, bool>((_, _) => _twi.CompleteConnect(false));

            _mockTwiEventHandler
                .Setup(m => m.WriteByte(It.IsAny<byte>()))
                .Callback<byte>(_ => _twi.CompleteWrite(false));

            _mockTwiEventHandler
                .Setup(m => m.ReadByte(It.IsAny<bool>()))
                .Callback<bool>(_ => _twi.CompleteRead(0xff));

            _twi.EventHandler = _mockTwiEventHandler.Object;
        }

        // Lets the wire time of the event in flight elapse (TWBR=0 makes a byte 144 cycles)
        private void AdvanceBus()
        {
            Cpu.Cycles += 200;
            Cpu.Tick();
        }

        [Test]
        public void ShouldCallStartEventWhenTwstaIsSet()
        {
            // Act
            Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
            Cpu.Cycles++;
            Cpu.Tick();

            // Assert
            _mockTwiEventHandler.Verify(t => t.Start(false), Times.Once);
        }

        [Test]
        public void ShouldConnectSuccessfullyInCaseOfRepeatedStart()
        {
            // Start condition
            Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
            Cpu.Cycles++;
            Cpu.Tick();

            _mockTwiEventHandler.Verify(t => t.Start(false), Times.Once);
            AdvanceBus();

            // Repeated start
            Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
            Cpu.Cycles++;
            Cpu.Tick();

            _mockTwiEventHandler.Verify(t => t.Start(true), Times.Once);
            AdvanceBus();

            // Now try to connect...
            Cpu.WriteData(TWDR, 0x80); // Address 0x40, write mode
            Cpu.WriteData(TWCR, TWINT | TWEN);
            Cpu.Cycles++;
            Cpu.Tick();

            _mockTwiEventHandler.Verify(t => t.ConnectToSlave(0x40, true), Times.Once);
        }

        [Test]
        public void ShouldSendStopConditionWhenTwstoIsSet()
        {
            // Send Start
            Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
            Cpu.Cycles++;
            Cpu.Tick();
            AdvanceBus();

            // Send Stop
            Cpu.WriteData(TWCR, TWINT | TWSTO | TWEN);
            Cpu.Cycles++;
            Cpu.Tick();

            // Assert
            _mockTwiEventHandler.Verify(t => t.Stop(), Times.Once);
        }

        [Test]
        public void ShouldSuccessfullyTransmitByteToSlave()
        {
            // based on the example in page 225 of the datasheet:
            // https://ww1.microchip.com/downloads/en/DeviceDoc/ATmega48A-PA-88A-PA-168A-PA-328-P-DS-DS40002061A.pdf
            var program = new AsmProgram(@$"
        ; register addresses
        _REPLACE TWSR, {TWSR}
        _REPLACE TWDR, {TWDR}
        _REPLACE TWCR, {TWCR}

        ; TWCR bits
        _REPLACE TWEN, {TWEN}
        _REPLACE TWSTO, {TWSTO}
        _REPLACE TWSTA, {TWSTA}
        _REPLACE TWINT, {TWINT}

        ; TWSR states
        _REPLACE START, 0x8         ; TWI start
        _REPLACE MT_SLA_ACK, 0x18   ; Slave Adresss ACK has been received
        _REPLACE MT_DATA_ACK, 0x28  ; Data ACK has been received

        ; Send start condition
        ldi r16, TWEN
        sbr r16, TWSTA
        sbr r16, TWINT
        sts TWCR, r16

        ; Wait for TWINT Flag set. This indicates that the START condition has been transmitted
        call wait_for_twint
        
        ; Check value of TWI Status Register. Mask prescaler bits. If status different from START go to ERROR
        lds r16, TWSR
        andi r16, 0xf8
        cpi r16, START
        brne error

        ; Load SLA_W into TWDR Register. Clear TWINT bit in TWCR to start transmission of address
        ; 0x44 = Address 0x22, write mode (R/W bit clear)
        _REPLACE SLA_W, 0x44
        ldi r16, SLA_W
        sts TWDR, r16
        ldi r16, TWINT
        sbr r16, TWEN
        sts TWCR, r16

        ; Wait for TWINT Flag set. This indicates that the SLA+W has been transmitted, and ACK/NACK has been received.
        call wait_for_twint

        ; Check value of TWI Status Register. Mask prescaler bits. If status different from MT_SLA_ACK go to ERROR
        lds r16, TWSR
        andi r16, 0xf8
        cpi r16, MT_SLA_ACK
        brne error

        ; Load DATA into TWDR Register. Clear TWINT bit in TWCR to start transmission of data
        _replace DATA, 0x55
        ldi r16, DATA
        sts TWDR, r16
        ldi r16, TWINT
        sbr r16, TWEN
        sts TWCR, r16

        ; Wait for TWINT Flag set. This indicates that the DATA has been transmitted, and ACK/NACK has been received
        call wait_for_twint

        ; Check value of TWI Status Register. Mask prescaler bits. If status different from MT_DATA_ACK go to ERROR
        lds r16, TWSR
        andi r16, 0xf8
        cpi r16, MT_DATA_ACK
        brne error

        ; Transmit STOP condition
        ldi r16, TWINT
        sbr r16, TWEN
        sbr r16, TWSTO
        sts TWCR, r16

        ; TWINT is not set after a STOP: wait for TWSTO to clear, which shows the STOP has been sent
        call wait_for_twsto

        ; Check value of TWI Status Register. The masked value should be 0xf8 once done
        lds r16, TWSR
        andi r16, 0xf8
        cpi r16, 0xf8
        brne error

        ; Indicate success by loading 0x42 into r17
        ldi r17, 0x42

        loop:
        jmp loop

        ; Busy-waits for the TWINT flag to be set
        wait_for_twint:
        lds r16, TWCR
        andi r16, TWINT
        breq wait_for_twint
        ret

        ; Busy-waits for the TWSTO flag to clear
        wait_for_twsto:
        lds r16, TWCR
        andi r16, TWSTO
        brne wait_for_twsto
        ret

        ; In case of an error, toggle a breakpoint
        error:
        break
").Compile();
            Cpu.LoadProgram(program.Program);
            var runner = new TestProgramRunner(Cpu, _ => { });
            _mockTwiEventHandler.Reset();

            _mockTwiEventHandler
                .Setup(t => t.Start(false))
                .Callback<bool>(_ => _twi.CompleteStart());

            _mockTwiEventHandler
                .Setup(t => t.ConnectToSlave(0x22, true))
                .Callback<byte, bool>((_, _) => _twi.CompleteConnect(true));

            _mockTwiEventHandler
                .Setup(t => t.WriteByte(0x55))
                .Callback<byte>(_ => _twi.CompleteWrite(true));

            _mockTwiEventHandler
                .Setup(t => t.Stop())
                .Callback(() => _twi.CompleteStop());

            // Step 1: wait for start condition
            runner.RunInstructions(4);
            _mockTwiEventHandler.Verify(t => t.Start(false), Times.Once);

            runner.RunInstructions(100);

            // Step 2: wait for slave connect in write mode
            runner.RunInstructions(100);
            _mockTwiEventHandler.Verify(t => t.ConnectToSlave(0x22, true), Times.Once);

            runner.RunInstructions(100);

            // Step 3: wait for first data byte
            runner.RunInstructions(100);
            _mockTwiEventHandler.Verify(t => t.WriteByte(0x55), Times.Once);

            runner.RunInstructions(100);

            // Step 4: wait for stop condition
            runner.RunInstructions(100);
            _mockTwiEventHandler.Verify(t => t.Stop(), Times.Once);

            runner.RunInstructions(100);

            // Step 5: wait for the assembly code to indicate success by settings r17 to 0x42
            runner.RunInstructions(100);
            Assert.That(Cpu.ReadData(R17), Is.EqualTo(0x42));
        }

        [Test]
        public void ShouldSuccessfullyReceiveByteFromSlave()
        {
            var program = new AsmProgram(@$"
        ; register addresses
        _REPLACE TWSR, {TWSR}
        _REPLACE TWDR, {TWDR}
        _REPLACE TWCR, {TWCR}
        
        ; TWCR bits
        _REPLACE TWEN, {TWEN}
        _REPLACE TWSTO, {TWSTO}
        _REPLACE TWSTA, {TWSTA}
        _REPLACE TWEA, {TWEA}
        _REPLACE TWINT, {TWINT}

        ; TWSR states
        _REPLACE START, 0x8         ; TWI start
        _REPLACE MT_SLAR_ACK, 0x40  ; Slave Adresss ACK has been received
        _REPLACE MT_DATA_RECV, 0x50 ; Data has been received
        _REPLACE MT_DATA_RECV_NACK, 0x58 ; Data has been received, NACK has been returned

        ; Send start condition
        ldi r16, TWEN
        sbr r16, TWSTA
        sbr r16, TWINT
        sts TWCR, r16

        ; Wait for TWINT Flag set. This indicates that the START condition has been transmitted
        call wait_for_twint
        
        ; Check value of TWI Status Register. Mask prescaler bits. If status different from START go to ERROR
        lds r16, TWSR
        andi r16, 0xf8
        ldi r18, START
        cpse r16, r18
        jmp error   ; only jump if r16 != r18 (START)

        ; Load SLA_R into TWDR Register. Clear TWINT bit in TWCR to start transmission of address
        ; 0xa1 = Address 0x50, read mode (R/W bit set)
        _REPLACE SLA_R, 0xa1
        ldi r16, SLA_R
        sts TWDR, r16
        ldi r16, TWINT
        sbr r16, TWEN
        sts TWCR, r16

        ; Wait for TWINT Flag set. This indicates that the SLA+W has been transmitted, and ACK/NACK has been received.
        call wait_for_twint

        ; Check value of TWI Status Register. Mask prescaler bits. If status different from MT_SLA_ACK go to ERROR
        lds r16, TWSR
        andi r16, 0xf8
        cpi r16, MT_SLAR_ACK
        brne error

        ; Clear TWINT bit in TWCR to receive the next byte, set TWEA to send ACK
        ldi r16, TWINT
        sbr r16, TWEA
        sbr r16, TWEN
        sts TWCR, r16

        ; Wait for TWINT Flag set. This indicates that the DATA has been received, and ACK has been transmitted
        call wait_for_twint

        ; Check value of TWI Status Register. Mask prescaler bits. If status different from MT_DATA_RECV go to ERROR
        lds r16, TWSR
        andi r16, 0xf8
        cpi r16, MT_DATA_RECV
        brne error

        ; Validate that we recieved the desired data - first byte should be 0x66
        lds r16, TWDR
        cpi r16, 0x66
        brne error

        ; Clear TWINT bit in TWCR to receive the next byte, this time we don't ACK
        ldi r16, TWINT
        sbr r16, TWEN
        sts TWCR, r16

        ; Wait for TWINT Flag set. This indicates that the DATA has been received, and NACK has been transmitted
        call wait_for_twint

        ; Check value of TWI Status Register. Mask prescaler bits. If status different from MT_DATA_RECV_NACK go to ERROR
        lds r16, TWSR
        andi r16, 0xf8
        cpi r16, MT_DATA_RECV_NACK
        brne error

        ; Validate that we recieved the desired data - second byte should be 0x77
        lds r16, TWDR
        cpi r16, 0x77
        brne error

        ; Transmit STOP condition
        ldi r16, TWINT
        sbr r16, TWEN
        sbr r16, TWSTO
        sts TWCR, r16

        ; TWINT is not set after a STOP: wait for TWSTO to clear, which shows the STOP has been sent
        call wait_for_twsto

        ; Check value of TWI Status Register. The masked value should be 0xf8 once done
        lds r16, TWSR
        andi r16, 0xf8
        cpi r16, 0xf8
        brne error

        ; Indicate success by loading 0x42 into r17
        ldi r17, 0x42

        loop:
        jmp loop

        ; Busy-waits for the TWINT flag to be set
        wait_for_twint:
        lds r16, TWCR
        andi r16, TWINT
        breq wait_for_twint
        ret

        ; Busy-waits for the TWSTO flag to clear
        wait_for_twsto:
        lds r16, TWCR
        andi r16, TWSTO
        brne wait_for_twsto
        ret

        ; In case of an error, toggle a breakpoint
        error:
        break
").Compile();
            Cpu.LoadProgram(program.Program);
            var runner = new TestProgramRunner(Cpu, _ => { });

            _mockTwiEventHandler
                .Setup(t => t.ConnectToSlave(0x50, false))
                .Callback<byte, bool>((_, _) => _twi.CompleteConnect(true));

            _mockTwiEventHandler
                .Setup(t => t.ReadByte(true))
                .Callback<bool>(_ => _twi.CompleteRead(0x66));

            _mockTwiEventHandler
                .Setup(t => t.ReadByte(false))
                .Callback<bool>(_ => _twi.CompleteRead(0x77));

            // Step 1: wait for start condition
            runner.RunInstructions(4);
            _mockTwiEventHandler.Verify(t => t.Start(false), Times.Once);

            runner.RunInstructions(100);

            // Step 2: wait for slave connect in read mode
            runner.RunInstructions(100);
            _mockTwiEventHandler.Verify(t => t.ConnectToSlave(0x50, false), Times.Once);

            runner.RunInstructions(100);

            // Step 3: send the first byte to the master, expect ack
            runner.RunInstructions(100);
            _mockTwiEventHandler.Verify(t => t.ReadByte(true), Times.Once);

            runner.RunInstructions(100);

            // Step 4: send the second byte to the master, expect nack
            runner.RunInstructions(100);
            _mockTwiEventHandler.Verify(t => t.ReadByte(false), Times.Once);

            runner.RunInstructions(100);

            // Step 5: wait for stop condition
            runner.RunInstructions(100);
            _mockTwiEventHandler.Verify(t => t.Stop(), Times.Once);

            runner.RunInstructions(100);

            // Step 6: wait for the assembly code to indicate success by settings r17 to 0x42
            runner.RunInstructions(100);
            Assert.That(Cpu.Mmio.Data[R17], Is.EqualTo(0x42));
        }
    }

    [TestFixture]
    public class BusTiming : AvrTestBase
    {
        private TwiPeripheral _twi;
        private DeferredHandler _handler;

        // Handler that only records the events; the test completes them when it wants.
        private class DeferredHandler(Func<TwiPeripheral> twi) : ITwiEventHandler
        {
            public int Starts;
            public bool CompleteStartInline = true;
            public void Start(bool repeated) { Starts++; if (CompleteStartInline) twi().CompleteStart(); }
            public void Stop() { }
            public void ConnectToSlave(byte address, bool write) { }
            public void WriteByte(byte data) { }
            public void ReadByte(bool ack) { }
        }

        private class AckingHandler(Func<TwiPeripheral> twi) : ITwiEventHandler
        {
            public void Start(bool repeated) => twi().CompleteStart();
            public void Stop() => twi().CompleteStop();
            public void ConnectToSlave(byte address, bool write) => twi().CompleteConnect(true);
            public void WriteByte(byte data) => twi().CompleteWrite(true);
            public void ReadByte(bool ack) => twi().CompleteRead(0x66);
        }

        protected override void SetupPeripherals()
        {
            _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, FREQ_16MHZ);
            _handler = new DeferredHandler(() => _twi);
            _twi.EventHandler = _handler;
        }

        private bool TwintSet => (Cpu.ReadData(TWCR) & TWINT) != 0;

        private void Run(int cycles)
        {
            for (var i = 0; i < cycles; i++)
            {
                Cpu.Cycles++;
                Cpu.Tick();
            }
        }

        // Cycles from the moment the TWCR write happens until TWINT reads back as set
        private int CyclesUntilTwint(int twcr)
        {
            var start = Cpu.Cycles;
            Cpu.WriteData(TWCR, (byte)twcr);
            var guard = 0;
            while (!TwintSet && guard++ < 1_000_000)
            {
                Cpu.Cycles++;
                Cpu.Tick();
            }
            return (int)(Cpu.Cycles - start);
        }

        [TestCase(72, 0, 161)]  // 100 kHz: period 160 cycles + 1 dispatch cycle
        [TestCase(12, 0, 41)]   // 400 kHz: period 40 cycles + 1
        [TestCase(12, 1, 113)]  // TWPS=1 (x4): period 16 + 2*12*4 = 112 cycles + 1
        [TestCase(2, 3, 273)]   // TWPS=3 (x64): period 16 + 2*2*64 = 272 cycles + 1
        public void StartTakesOneSclPeriod(int twbr, int twps, int expected)
        {
            Cpu.WriteData(TWBR, (byte)twbr);
            Cpu.WriteData(TWSR, (byte)(0xf8 | twps));

            Assert.That(CyclesUntilTwint(TWINT | TWSTA | TWEN), Is.EqualTo(expected));
            Assert.That(_twi.Status, Is.EqualTo(0x08));
        }

        [Test]
        public void ByteWriteTakesNineSclPeriods()
        {
            Cpu.WriteData(TWBR, 72);
            _twi.EventHandler = new AckingHandler(() => _twi);
            CyclesUntilTwint(TWINT | TWSTA | TWEN);

            Cpu.WriteData(TWDR, 0x44);
            Assert.That(CyclesUntilTwint(TWINT | TWEN), Is.EqualTo(1 + 9 * 160));
            Assert.That(_twi.Status, Is.EqualTo(0x18));

            Cpu.WriteData(TWDR, 0x55);
            Assert.That(CyclesUntilTwint(TWINT | TWEN), Is.EqualTo(1 + 9 * 160));
            Assert.That(_twi.Status, Is.EqualTo(0x28));

            // TWINT is not set after a STOP: TWSTO clears once it has been sent
            var start = Cpu.Cycles;
            Cpu.WriteData(TWCR, TWINT | TWEN | TWSTO);
            while ((Cpu.ReadData(TWCR) & TWSTO) != 0 && Cpu.Cycles - start < 1_000_000) Run(1);
            Assert.That(Cpu.Cycles - start, Is.EqualTo(1 + 160));
            Assert.That(TwintSet, Is.False);
            Assert.That(_twi.Status, Is.EqualTo(0xf8));
        }

        [Test]
        public void ByteReadTakesNineSclPeriods()
        {
            Cpu.WriteData(TWBR, 12);
            _twi.EventHandler = new AckingHandler(() => _twi);
            CyclesUntilTwint(TWINT | TWSTA | TWEN);
            Cpu.WriteData(TWDR, 0xa1);
            CyclesUntilTwint(TWINT | TWEN);

            Assert.That(CyclesUntilTwint(TWINT | TWEN | TWEA), Is.EqualTo(1 + 9 * 40));
            Assert.That(_twi.Status, Is.EqualTo(0x50));
            Assert.That(Cpu.ReadData(TWDR), Is.EqualTo(0x66));
        }

        [Test]
        public void LateCompletionGetsNoExtraDelay()
        {
            Cpu.WriteData(TWBR, 12); // start wire time: 40 cycles
            _handler.CompleteStartInline = false;
            Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
            Run(1);
            Assert.That(_handler.Starts, Is.EqualTo(1));

            Run(5000); // the external model takes much longer than the wire time
            Assert.That(TwintSet, Is.False);

            _twi.CompleteStart();
            Assert.That(TwintSet, Is.True);
            Assert.That(_twi.Status, Is.EqualTo(0x08));
        }

        [Test]
        public void EarlyCompletionIsHeldUntilWireTimeElapses()
        {
            Cpu.WriteData(TWBR, 12);
            _handler.CompleteStartInline = false;
            Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
            Run(1);       // dispatched here
            Run(10);
            _twi.CompleteStart(); // 10 cycles in, wire time is 40

            Assert.That(TwintSet, Is.False);
            Run(29);
            Assert.That(TwintSet, Is.False);
            Run(1);
            Assert.That(TwintSet, Is.True);
        }

        [Test]
        public void TwcrWriteWhileBusyIsIgnored()
        {
            Cpu.WriteData(TWBR, 12);
            Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
            Run(1);
            Run(10); // event in flight

            Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
            Run(100);

            Assert.That(_handler.Starts, Is.EqualTo(1));
            Assert.That(TwintSet, Is.True);
        }

        [Test]
        public void ResetDropsDeferredCompletion()
        {
            Cpu.WriteData(TWBR, 72);
            Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
            Run(10);
            Cpu.Reset();
            Run(1000);

            Assert.That(TwintSet, Is.False);
            Assert.That(_twi.Status, Is.EqualTo(0xf8));
        }

        [Test]
        public void EmulateBusTimingFalseCompletesOnNextCycle()
        {
            Cpu.WriteData(TWBR, 72);
            _twi.EmulateBusTiming = false;

            Assert.That(CyclesUntilTwint(TWINT | TWSTA | TWEN), Is.EqualTo(1));
        }
    }

    [TestFixture]
    public class SlaveMode : AvrTestBase
    {
        const int FREQ_16MHZ = 16_000_000;
        const int TWSR = 0xb9;
        const int TWAR = 0xba;
        const int TWDR = 0xbb;
        const int TWCR = 0xbc;
        const int TWAMR = 0xbd;
        const int SREG = 95;

        const int TWIE = 1;
        const int TWEN = 4;
        const int TWEA = 0x40;
        const int TWINT = 0x80;

        const int STATUS_SLAVE_SLAW_ACK = 0x60;
        const int STATUS_SLAVE_GCALL_ACK = 0x70;
        const int STATUS_SLAVE_DATA_RX_ACK = 0x80;
        const int STATUS_SLAVE_DATA_RX_NACK = 0x88;
        const int STATUS_SLAVE_SLAR_ACK = 0xA8;
        const int TWSR_TWS_MASK = 0xf8;

        private TwiPeripheral _twi;
        private Mock<ITwiEventHandler> _mockTwiEventHandler;

        protected override void SetupPeripherals()
        {
            _twi = new TwiPeripheral(Cpu, TwiPeripheral.TwiConfig, FREQ_16MHZ);

            _mockTwiEventHandler = new Mock<ITwiEventHandler>();

            _mockTwiEventHandler
                .Setup(t => t.Start(It.IsAny<bool>()))
                .Callback<bool>(_ => _twi.CompleteStart());

            _mockTwiEventHandler
                .Setup(m => m.Start(It.IsAny<bool>()))
                .Callback<bool>(_ => _twi.CompleteStart());

            _mockTwiEventHandler
                .Setup(m => m.Stop())
                .Callback(() => _twi.CompleteStop());

            _mockTwiEventHandler
                .Setup(m => m.ConnectToSlave(It.IsAny<byte>(), It.IsAny<bool>()))
                .Callback<byte, bool>((_, _) => _twi.CompleteConnect(false));

            _mockTwiEventHandler
                .Setup(m => m.WriteByte(It.IsAny<byte>()))
                .Callback<byte>(_ => _twi.CompleteWrite(false));

            _mockTwiEventHandler
                .Setup(m => m.ReadByte(It.IsAny<bool>()))
                .Callback<bool>(_ => _twi.CompleteRead(0xff));

            _twi.EventHandler = _mockTwiEventHandler.Object;
        }

        [Test(Description = "Address match: TWINT is set and TWSR=0x60 when SLA+W matches TWAR")]
        public void SlaveAddressMatch_SetsInterrupt()
        {
            // Own address = 0x48, written into TWAR bits 7:1
            Cpu.Mmio.Data[TWAR] = 0x48 << 1;

            // Listen for the address (TWEA) and clear TWINT left from construction
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);

            var matched = _twi.SimulateIncomingAddress(0x48, isWrite: true);

            Assert.Multiple(() =>
            {
                Assert.That(matched, Is.True, "SimulateIncomingAddress must return true on match");
                Assert.That(Cpu.Mmio.Data[TWSR] & TWSR_TWS_MASK, Is.EqualTo(STATUS_SLAVE_SLAW_ACK),
                    "TWSR must be 0x60 after SLA+W match");
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo(TWINT),
                    "TWINT must be set after address match");
            });
        }

        [Test(Description = "Address mismatch: TWINT stays clear when address does not match TWAR")]
        public void SlaveAddressNoMatch_NoInterrupt()
        {
            Cpu.Mmio.Data[TWAR] = (byte)(0x48 << 1);

            // Clear TWINT
            Cpu.WriteData((ushort)TWCR, (byte)(TWEN | TWEA | TWINT));

            var matched = _twi.SimulateIncomingAddress(0x50, isWrite: true);

            Assert.Multiple(() =>
            {
                Assert.That(matched, Is.False, "SimulateIncomingAddress must return false on mismatch");
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero,
                    "TWINT must not be set when address does not match");
            });
        }

        [Test(Description = "Slave receive: SimulateIncomingData stores byte in TWDR and raises TWINT")]
        public void SlaveReceive_DeliversByte()
        {
            Cpu.Mmio.Data[TWAR] = (byte)(0x48 << 1);
            Cpu.WriteData((ushort)TWCR, (byte)(TWEN | TWEA | TWINT));

            _twi.SimulateIncomingAddress(0x48, isWrite: true);
            // Clear TWINT before data phase
            Cpu.WriteData((ushort)TWCR, (byte)(TWEN | TWEA | TWINT));
            _twi.SimulateIncomingData(0x5A);

            Assert.Multiple(() =>
            {
                Assert.That(Cpu.Mmio.Data[TWDR], Is.EqualTo(0x5A), "TWDR must hold the received byte");
                Assert.That(Cpu.Mmio.Data[TWSR] & TWSR_TWS_MASK, Is.EqualTo(STATUS_SLAVE_DATA_RX_ACK),
                    "TWSR must be 0x80 (data received, ACK)");
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo(TWINT), "TWINT must be set");
            });
        }

        [Test(Description = "Slave receive: SimulateIncomingStop sets TWSR=0xA0 (TW_SR_STOP) and raises TWINT")]
        public void SlaveReceive_StopCompletesTransaction()
        {
            const int STATUS_SLAVE_STOP = 0xA0;

            Cpu.Mmio.Data[TWAR] = (byte)(0x48 << 1);
            Cpu.WriteData((ushort)TWCR, (byte)(TWEN | TWEA | TWINT));

            // SLA+W (0x60) → data (0x80) → STOP (0xA0): the full slave-receiver sequence.
            _twi.SimulateIncomingAddress(0x48, isWrite: true);
            Cpu.WriteData((ushort)TWCR, (byte)(TWEN | TWEA | TWINT));
            _twi.SimulateIncomingData(0x5A);
            Cpu.WriteData((ushort)TWCR, (byte)(TWEN | TWEA | TWINT));
            _twi.SimulateIncomingStop();

            Assert.Multiple(() =>
            {
                Assert.That(Cpu.Mmio.Data[TWSR] & TWSR_TWS_MASK, Is.EqualTo(STATUS_SLAVE_STOP),
                    "TWSR must be 0xA0 (STOP/repeated START received while addressed as slave)");
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo(TWINT), "TWINT must be set");
            });
        }

        [Test(Description = "General call: TWINT is set and TWSR=0x70 when TWAR bit0=1 and address=0x00")]
        public void GeneralCall_WhenEnabled()
        {
            // Own address 0x48, general call enable (bit 0)
            Cpu.Mmio.Data[TWAR] = (byte)((0x48 << 1) | 0x01);
            Cpu.WriteData((ushort)TWCR, (byte)(TWEN | TWEA | TWINT));

            var matched = _twi.SimulateIncomingAddress(0x00, isWrite: true);

            Assert.Multiple(() =>
            {
                Assert.That(matched, Is.True, "General call must match when TWGCE=1");
                Assert.That(Cpu.Mmio.Data[TWSR] & TWSR_TWS_MASK, Is.EqualTo(STATUS_SLAVE_GCALL_ACK),
                    "TWSR must be 0x70 for general call");
            });
        }

        [Test(Description = "TWAMR: masked address bits are ignored during address comparison")]
        public void TWAMR_MasksAddressBits()
        {
            // Own address = 0x48 (0b1001000), mask upper bit so 0x48 and 0x08 both match
            Cpu.Mmio.Data[TWAR] = (byte)(0x48 << 1);
            Cpu.Mmio.Data[TWAMR] = (byte)(0x40 << 1); // mask bit 6 of address

            Cpu.WriteData((ushort)TWCR, (byte)(TWEN | TWEA | TWINT));

            // 0x08 differs from 0x48 only in bit 6, which is masked → should match
            var matched = _twi.SimulateIncomingAddress(0x08, isWrite: true);

            Assert.That(matched, Is.True, "Address differing only in masked bits must still match");
        }

        [Test(Description = "SLA+R: TWSR=0xA8 when SLA+R matches and ReadSlaveTransmitByte returns TWDR")]
        public void SlaveTransmit_AddressMatch()
        {
            Cpu.Mmio.Data[TWAR] = (byte)(0x48 << 1);
            Cpu.WriteData((ushort)TWCR, (byte)(TWEN | TWEA | TWINT));

            var matched = _twi.SimulateIncomingAddress(0x48, isWrite: false);
            // "TWDR always contains the last byte present on the bus" (TWDR): the SLA+R, until the firmware loads its byte
            Assert.That(Cpu.Mmio.Data[TWDR], Is.EqualTo((0x48 << 1) | 1));
            Cpu.WriteData((ushort)TWDR, 0xDE); // firmware loads TX byte on 0xA8

            Assert.Multiple(() =>
            {
                Assert.That(matched, Is.True);
                Assert.That(Cpu.Mmio.Data[TWSR] & TWSR_TWS_MASK, Is.EqualTo(STATUS_SLAVE_SLAR_ACK),
                    "TWSR must be 0xA8 for SLA+R match");
                Assert.That(_twi.ReadSlaveTransmitByte(), Is.EqualTo(0xDE),
                    "ReadSlaveTransmitByte must return the byte firmware placed in TWDR");
            });
        }

        [Test]
        public void ShouldReceiveByte()
        {
            var asmCode = $@"
        ldi r16, 0x44
        sts {TWAR}, r16
        
        ldi r16, {TWINT | TWEA | TWEN}
        sts {TWCR}, r16
        
        call wait_for_twint
        
        lds r16, {TWSR}
        andi r16, 0xf8
        cpi r16, 0x60
        breq skip_err_1
        jmp error
        skip_err_1:
        
        ldi r16, {TWINT | TWEA | TWEN}
        sts {TWCR}, r16
        
        call wait_for_twint
        
        lds r16, {TWSR}
        andi r16, 0xf8
        cpi r16, 0x80
        breq skip_err_2
        jmp error
        skip_err_2:
        
        lds r17, {TWDR}
        
        loop: jmp loop
        
        wait_for_twint:
        lds r16, {TWCR}
        andi r16, {TWINT}
        breq wait_for_twint
        ret
        
        error: break
    ";

            var program = new AsmProgram(asmCode).Compile();
            Cpu.LoadProgram(program.Program);

            var runner = new TestProgramRunner(Cpu,
                _ => { Console.WriteLine($"[AVR CRASH] Breakpoint hit at PC: {Cpu.Pc}"); });


            runner.RunInstructions(32);

            var matched = _twi.SimulateIncomingAddress(0x22, isWrite: true);
            Assert.That(matched, Is.True, "The AVR should recognize its address and wake up");

            runner.RunInstructions(32);

            _twi.SimulateIncomingData(0x55);

            runner.RunInstructions(32);

            Assert.That(Cpu.Mmio.Data[17], Is.EqualTo(0x55), "The assembler did not reach the success instruction");
        }

        [Test(Description = "Integration: AVR acts as a Slave Transmitter and sends a byte to an external Master")]
        public void ShouldTransmitByteActingAsSlave()
        {
            var asmCode = $@"
        ldi r16, 0x44
        sts {TWAR}, r16
        
        ldi r16, {TWINT | TWEA | TWEN}
        sts {TWCR}, r16
        
        call wait_for_twint
        
        lds r16, {TWSR}
        andi r16, 0xf8
        cpi r16, 0xA8
        breq skip_err_1
        jmp error
        skip_err_1:
        
        ldi r16, 0xDE
        sts {TWDR}, r16
        
        ldi r16, {TWINT | TWEA | TWEN}
        sts {TWCR}, r16
        
        ldi r17, 0x42
        loop: jmp loop
        
        wait_for_twint:
        lds r16, {TWCR}
        andi r16, {TWINT}
        breq wait_for_twint
        ret
        
        error: break
    ";

            var program = new AsmProgram(asmCode).Compile();
            Cpu.LoadProgram(program.Program);

            var runner = new TestProgramRunner(Cpu,
                _ => { Console.WriteLine($"[AVR CRASH] Breakpoint hit at PC: {Cpu.Pc}"); });

            runner.RunInstructions(32);

            var matched = _twi.SimulateIncomingAddress(0x22, isWrite: false);
            Assert.That(matched, Is.True, "The AVR should recognize its address and wake up");

            runner.RunInstructions(32);

            var transmittedByte = _twi.ReadSlaveTransmitByte();
            Assert.Multiple(() =>
            {
                Assert.That(transmittedByte, Is.EqualTo(0xDE), "The AVR firmware did not place the byte 0xDE in the TWDR register");
                Assert.That(Cpu.Mmio.Data[17], Is.EqualTo(0x42), "The assembler did not reach the success instruction");
            });
        }

        [Test (Description = "TWEA=0: SimulateIncomingData returns NACK status when TWEA is cleared")]
        public void ShouldReturnNackWhenTweaIsClearedDuringReceive ()
        {
            Cpu.Mmio.Data[TWAR] = 0x48 << 1;

            Cpu.WriteData (TWCR, TWEN | TWEA | TWINT);

            _twi.SimulateIncomingAddress (0x48, isWrite: true);

            // The firmware answers the address with TWEA clear: the next byte is not acknowledged
            Cpu.WriteData (TWCR, TWEN | TWINT);
            _twi.SimulateIncomingData (0x5A);

            Assert.Multiple (() => {
                Assert.That (Cpu.Mmio.Data[TWDR], Is.EqualTo (0x5A), "TWDR must still hold the received byte");

                Assert.That (Cpu.Mmio.Data[TWSR] & TWSR_TWS_MASK, Is.EqualTo (STATUS_SLAVE_DATA_RX_NACK),
                    "TWSR must be 0x88 (data received, NACK) because TWEA was 0");

                Assert.That (Cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo (TWINT), "TWINT must be set");
            });
        }

        [Test(Description = "SlaveAddress property returns the upper 7 bits of TWAR")]
        public void SlaveAddress_ReturnsCurrentTwarAddress()
        {
            // Write 0x90 directly to the TWAR data array (address 0x48 << 1 = 0x90)
            Cpu.Mmio.Data[TWAR] = 0x90;
            Assert.That(_twi.SlaveAddress, Is.EqualTo(0x48));

            // Write 0x44 (address 0x22)
            Cpu.Mmio.Data[TWAR] = 0x44;
            Assert.That(_twi.SlaveAddress, Is.EqualTo(0x22));

            // TWGCE bit (bit 0) must not affect the address
            Cpu.Mmio.Data[TWAR] = (byte)(0x90 | 0x01);
            Assert.That(_twi.SlaveAddress, Is.EqualTo(0x48));
        }

        [Test(Description = "SlaveAddressChanged event fires with the new address when TWAR is written via Cpu.WriteData")]
        public void SlaveAddressChanged_FiredWhenTwarWrittenViaCpu()
        {
            byte? receivedAddress = null;
            _twi.SlaveAddressChanged += addr => receivedAddress = addr;

            Cpu.WriteData((ushort)TWAR, 0x90); // address 0x48
            Assert.That(receivedAddress, Is.EqualTo(0x48), "Event must fire with address 0x48 when TWAR=0x90");

            receivedAddress = null;
            Cpu.WriteData((ushort)TWAR, 0x44); // address 0x22
            Assert.That(receivedAddress, Is.EqualTo(0x22), "Event must fire with address 0x22 when TWAR=0x44");
        }

        [Test(Description = "SlaveAddressChanged event fires with zero when TWAR is cleared")]
        public void SlaveAddressChanged_FiredWithZeroWhenTwarCleared()
        {
            byte? receivedAddress = null;
            _twi.SlaveAddressChanged += addr => receivedAddress = addr;

            Cpu.WriteData((ushort)TWAR, 0x00);
            Assert.That(receivedAddress, Is.EqualTo(0), "Event must fire with address 0 when TWAR is cleared");
        }

        [Test(Description = "SlaveAddressChanged event fires when TWAR is written via AVR sts instruction")]
        public void SlaveAddressChanged_FiredViaAssemblyStoreInstruction()
        {
            var asmCode = $@"
        ldi r16, 0x44
        sts {TWAR}, r16
        break
    ";
            var program = new AsmProgram(asmCode).Compile();
            Cpu.LoadProgram(program.Program);

            byte? receivedAddress = null;
            _twi.SlaveAddressChanged += addr => receivedAddress = addr;

            var runner = new TestProgramRunner(Cpu, _ => { });
            runner.RunInstructions(4);

            Assert.Multiple(() =>
            {
                Assert.That(receivedAddress, Is.EqualTo(0x22),
                    "SlaveAddressChanged must fire with 0x22 when sts TWAR,r16 stores 0x44");
                Assert.That(_twi.SlaveAddress, Is.EqualTo(0x22),
                    "SlaveAddress property must reflect the value written by the sts instruction");
            });
        }

        [Test(Description = "Interrupt: Jumps to TWI vector only when TWIE and Global Interrupts are enabled")]
        public void SlaveAddressMatch_JumpsToInterruptOnlyWhenEnabled()
        {
            const int INT_TWI = 0x30;

            Cpu.Mmio.Data[SREG] = 0x80;
            Cpu.Mmio.Data[TWAR] = 0x48 << 1;

            // Enable TWI, listen for the address and clear TWINT, but do NOT set TWIE
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);

            _twi.SimulateIncomingAddress(0x48, isWrite: true);
            Cpu.Tick(); // Allow CPU to process pending interrupts

            Assert.Multiple(() => {
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo(TWINT), "TWINT flag should be set");
                Assert.That(Cpu.Pc, Is.EqualTo(0), "CPU should NOT jump to interrupt vector because TWIE is 0");
            });

            // End that transfer with TWIE still clear
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
            _twi.SimulateIncomingStop();

            // Reset TWINT, keep TWI enabled, AND enable TWIE
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT | TWIE);

            _twi.SimulateIncomingAddress(0x48, isWrite: true);
            Cpu.Tick();

            Assert.Multiple(() => {
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo(TWINT), "TWINT is not cleared by hardware when the vector is taken");
                Assert.That(Cpu.Pc, Is.EqualTo(INT_TWI), "CPU should jump to TWI interrupt vector because TWIE is 1");
            });
        }

        // TWAR written, the TWI listening for its address, TWINT clear
        private void Listen(byte twar = 0x48 << 1)
        {
            Cpu.Mmio.Data[TWAR] = twar;
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
        }

        private int StatusCode => Cpu.Mmio.Data[TWSR] & TWSR_TWS_MASK;

        [Test(Description = "Address: not acknowledged while TWEA or TWEN is clear, the device being disconnected from the bus")]
        public void SlaveAddress_NotAcknowledgedWithoutTweaOrTwen()
        {
            Cpu.Mmio.Data[TWAR] = 0x48 << 1;

            Cpu.WriteData(TWCR, TWEN | TWINT);
            var withoutTwea = _twi.SimulateIncomingAddress(0x48, isWrite: true);
            Cpu.WriteData(TWCR, TWEA | TWINT);
            var withoutTwen = _twi.SimulateIncomingAddress(0x48, isWrite: true);

            Assert.Multiple(() =>
            {
                Assert.That(withoutTwea, Is.False, "TWEA clear");
                Assert.That(withoutTwen, Is.False, "TWEN clear");
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero, "no status is raised");
            });
        }

        [Test(Description = "Slave transmit: the master's ACK asks for the next byte (0xB8), its NACK ends the transfer (0xC0)")]
        public void SlaveTransmit_AckThenNack()
        {
            Listen();
            _twi.SimulateIncomingAddress(0x48, isWrite: false);
            var stretchedAfterAddress = _twi.IsClockStretched;

            Cpu.Mmio.Data[TWDR] = 0x11;
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
            var stretchedAfterRelease = _twi.IsClockStretched;
            var first = _twi.ReadSlaveTransmitByte();
            _twi.SimulateIncomingAck(true);
            var afterAck = StatusCode;

            Cpu.Mmio.Data[TWDR] = 0x22;
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
            var second = _twi.ReadSlaveTransmitByte();
            _twi.SimulateIncomingAck(false);
            var afterNack = StatusCode;

            Assert.Multiple(() =>
            {
                Assert.That(stretchedAfterAddress, Is.True, "SCL is held until the firmware answers 0xA8");
                Assert.That(stretchedAfterRelease, Is.False);
                Assert.That(first, Is.EqualTo(0x11));
                Assert.That(afterAck, Is.EqualTo(0xB8), "data transmitted, ACK received");
                Assert.That(second, Is.EqualTo(0x22));
                Assert.That(afterNack, Is.EqualTo(0xC0), "data transmitted, NACK received");
                Assert.That(_twi.ReadSlaveTransmitByte(), Is.EqualTo(0xFF), "no longer addressed: SDA is released");
            });
        }

        [Test(Description = "Slave transmit: an ACK after the byte sent with TWEA clear gives 0xC8, and the master then reads ones")]
        public void SlaveTransmit_LastByteAcknowledged()
        {
            Listen();
            _twi.SimulateIncomingAddress(0x48, isWrite: false);
            Cpu.Mmio.Data[TWDR] = 0x33;
            Cpu.WriteData(TWCR, TWEN | TWINT); // TWEA clear: the last byte

            _twi.SimulateIncomingAck(true);
            var status = StatusCode;
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
            _twi.SimulateIncomingAck(true); // the master keeps reading

            Assert.Multiple(() =>
            {
                Assert.That(status, Is.EqualTo(0xC8), "last data byte transmitted, ACK received");
                Assert.That(_twi.ReadSlaveTransmitByte(), Is.EqualTo(0xFF));
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero, "a device that is not addressed ignores the master");
            });
        }

        [Test(Description = "Slave transmit: the STOP that follows the master's NACK raises no status")]
        public void SlaveTransmit_StopRaisesNothing()
        {
            Listen();
            _twi.SimulateIncomingAddress(0x48, isWrite: false);
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
            _twi.SimulateIncomingAck(false);
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);

            _twi.SimulateIncomingStop();

            Assert.Multiple(() =>
            {
                Assert.That(StatusCode, Is.EqualTo(0xF8), "0xA0 belongs to the slave receiver");
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero);
            });
        }

        [Test(Description = "General call: data bytes report 0x90 with ACK and 0x98 with NACK")]
        public void GeneralCall_DataStatuses()
        {
            Listen((0x48 << 1) | 0x01);
            _twi.SimulateIncomingAddress(0x00, isWrite: true);

            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
            var acked = _twi.SimulateIncomingData(0x01);
            var withAck = StatusCode;
            Cpu.WriteData(TWCR, TWEN | TWINT); // TWEA clear
            var nacked = _twi.SimulateIncomingData(0x02);
            var withNack = StatusCode;

            Assert.Multiple(() =>
            {
                Assert.That(acked, Is.True);
                Assert.That(withAck, Is.EqualTo(0x90));
                Assert.That(nacked, Is.False);
                Assert.That(withNack, Is.EqualTo(0x98));
            });
        }

        [Test(Description = "Slave receive: a byte for a device that is not addressed changes nothing")]
        public void SlaveReceive_IgnoredWhenNotAddressed()
        {
            Listen();
            Cpu.Mmio.Data[TWDR] = 0x11;

            var acked = _twi.SimulateIncomingData(0x5A);

            Assert.Multiple(() =>
            {
                Assert.That(acked, Is.False);
                Assert.That(Cpu.Mmio.Data[TWDR], Is.EqualTo(0x11));
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero);
            });
        }

        [Test(Description = "Slave receive: after a NACK the device is no longer addressed, so the STOP raises no 0xA0")]
        public void SlaveReceive_NackLeavesAddressedState()
        {
            Listen();
            _twi.SimulateIncomingAddress(0x48, isWrite: true);
            Cpu.WriteData(TWCR, TWEN | TWINT); // TWEA clear: the next byte is not acknowledged
            _twi.SimulateIncomingData(0x5A);
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);

            _twi.SimulateIncomingStop();

            Assert.Multiple(() =>
            {
                Assert.That(StatusCode, Is.EqualTo(0xF8));
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero);
            });
        }

        [Test(Description = "Address 0: a device that never set TWAR answers neither the general call nor the START byte")]
        public void AddressZero_NotAcknowledgedWithoutAnAddress()
        {
            Listen(twar: 0xfe); // what a plain Wire.begin() leaves: TWEN and TWEA set, TWAR at its reset value

            var generalCall = _twi.SimulateIncomingAddress(0x00, isWrite: true);
            var startByte = _twi.SimulateIncomingAddress(0x00, isWrite: false);

            Assert.Multiple(() =>
            {
                Assert.That(generalCall, Is.False, "TWGCE is clear");
                Assert.That(startByte, Is.False);
                Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero);
            });
        }

        [Test(Description = "Repeated START: the receiver sees 0xA0 first, and the address is taken once the firmware has answered it")]
        public void RepeatedStart_EndsTheTransferBeforeTheNewAddress()
        {
            Listen();
            _twi.SimulateIncomingAddress(0x48, isWrite: true);
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
            _twi.SimulateIncomingData(0x07);
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);

            var first = _twi.SimulateIncomingAddress(0x48, isWrite: false);
            var afterFirst = StatusCode;
            var whileStretched = _twi.SimulateIncomingAddress(0x48, isWrite: false);
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
            var second = _twi.SimulateIncomingAddress(0x48, isWrite: false);

            Assert.Multiple(() =>
            {
                Assert.That(first, Is.False, "the address cannot be clocked before the firmware handles 0xA0");
                Assert.That(afterFirst, Is.EqualTo(0xA0));
                Assert.That(whileStretched, Is.False);
                Assert.That(second, Is.True);
                Assert.That(StatusCode, Is.EqualTo(STATUS_SLAVE_SLAR_ACK));
            });
        }

        [Test(Description = "Clock stretching: an event that arrives before the firmware answered the previous status is ignored")]
        public void EventsWhileStretched_AreIgnored()
        {
            Listen();
            _twi.SimulateIncomingAddress(0x48, isWrite: true); // 0x60 waits for the firmware

            var early = _twi.SimulateIncomingData(0x01);
            _twi.SimulateIncomingStop();

            Assert.Multiple(() =>
            {
                Assert.That(early, Is.False);
                Assert.That(StatusCode, Is.EqualTo(STATUS_SLAVE_SLAW_ACK), "the firmware still has 0x60 to handle");
                Assert.That(_twi.IsClockStretched, Is.True);
            });
        }

        [Test(Description = "TWEN cleared: the transfer in progress is over, a later byte raises nothing")]
        public void DisablingTwi_EndsTheTransfer()
        {
            Listen();
            _twi.SimulateIncomingAddress(0x48, isWrite: true);
            Cpu.WriteData(TWCR, 0); // TWEN clear, with 0x60 still unanswered

            var acked = _twi.SimulateIncomingData(0x01);
            Cpu.WriteData(TWCR, TWEN | TWEA); // enabled again, as Wire.begin does, without touching TWINT
            var addressedAgain = _twi.SimulateIncomingAddress(0x48, isWrite: true);

            Assert.Multiple(() =>
            {
                Assert.That(acked, Is.False);
                Assert.That(addressedAgain, Is.True, "nothing is left of the transfer that was cut short");
            });
        }

        [Test(Description = "After a slave transfer TWSR reads 0xF8, and the device's own START is a START, not a repeated one")]
        public void AfterSlaveTransfer_OwnStartIsNotRepeated()
        {
            Listen();
            _twi.SimulateIncomingAddress(0x48, isWrite: true);
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
            _twi.SimulateIncomingStop();
            Cpu.WriteData(TWCR, TWEN | TWEA | TWINT);
            var idle = StatusCode;

            Cpu.WriteData(TWCR, TWINT | TWSTA | TWEN);
            Cpu.Cycles++;
            Cpu.Tick();        // the START is dispatched
            Cpu.Cycles += 200;
            Cpu.Tick();        // its wire time has passed

            Assert.Multiple(() =>
            {
                Assert.That(idle, Is.EqualTo(0xF8));
                Assert.That(StatusCode, Is.EqualTo(0x08), "START, not 0x10");
            });
            _mockTwiEventHandler.Verify(t => t.Start(false), Times.Once);
        }

        [Test(Description = "Firmware: a polled slave transmitter sends three bytes and stops on the master's NACK")]
        public void ShouldTransmitSeveralBytesActingAsSlave()
        {
            var asmCode = $@"
        ldi r16, 0x44
        sts {TWAR}, r16
        ldi r20, 0x11

        ldi r16, {TWINT | TWEA | TWEN}
        sts {TWCR}, r16

        next:
        call wait_for_twint
        lds r16, {TWSR}
        andi r16, 0xf8
        cpi r16, 0xA8
        breq send
        cpi r16, 0xB8
        breq send
        cpi r16, 0xC0
        breq done
        jmp error

        send:
        sts {TWDR}, r20
        subi r20, 0xEF
        ldi r16, {TWINT | TWEA | TWEN}
        sts {TWCR}, r16
        jmp next

        done:
        ldi r17, 0x42
        ldi r16, {TWINT | TWEA | TWEN}
        sts {TWCR}, r16
        loop: jmp loop

        wait_for_twint:
        lds r16, {TWCR}
        andi r16, {TWINT}
        breq wait_for_twint
        ret

        error: break
    ";

            var program = new AsmProgram(asmCode).Compile();
            Cpu.LoadProgram(program.Program);
            var runner = new TestProgramRunner(Cpu,
                _ => { Console.WriteLine($"[AVR CRASH] Breakpoint hit at PC: {Cpu.Pc}"); });
            runner.RunInstructions(32);

            Assert.That(_twi.SimulateIncomingAddress(0x22, isWrite: false), Is.True);
            var sent = new List<byte>();
            for (var i = 0; i < 3; i++)
            {
                runner.RunInstructions(32);
                Assert.That(_twi.IsClockStretched, Is.False, "the firmware loaded TWDR and released SCL");
                sent.Add(_twi.ReadSlaveTransmitByte());
                _twi.SimulateIncomingAck(i < 2);
            }
            runner.RunInstructions(32);

            Assert.Multiple(() =>
            {
                Assert.That(sent, Is.EqualTo(new byte[] { 0x11, 0x22, 0x33 }));
                Assert.That(Cpu.Mmio.Data[17], Is.EqualTo(0x42), "the firmware saw the NACK as 0xC0");
            });
        }
    }


    [Test]
    public void TwcrWriteOfZeroKeepsTwint()
    {
        Cpu.Mmio.Data[TWCR] = TWINT | TWEN;
        Cpu.WriteData(TWCR, TWEN | TWIE);

        Assert.That(Cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo(TWINT));
    }
}
