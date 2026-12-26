using System.Text;
using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

public class UsartPeripheral
{
    const int UCSRA_RXC = 0x80; // USART Receive Complete
    const int UCSRA_TXC = 0x40; // USART Transmit Complete
    const int UCSRA_UDRE = 0x20; // USART Data Register Empty
    const int UCSRA_FE = 0x10; // Frame Error
    const int UCSRA_DOR = 0x08; // Data OverRun
    const int UCSRA_UPE = 0x04; // USART Parity Error
    const int UCSRA_U2X = 0x02; // Double the USART Transmission Speed
    const int UCSRA_MPCM = 0x01; // Multi-processor Communication Mode
    const int UCSRA_CFG_MASK = UCSRA_U2X;
    // Status bits the firmware cannot write (datasheet 19.10.2). A write to UCSRA preserves
    // them; TXC is cleared only by writing a one to it, handled separately.
    const int UCSRA_READ_ONLY_MASK = UCSRA_RXC | UCSRA_TXC | UCSRA_UDRE | UCSRA_FE | UCSRA_DOR | UCSRA_UPE;
    const int UCSRB_RXCIE = 0x80; // RX Complete Interrupt Enable
    const int UCSRB_TXCIE = 0x40; // TX Complete Interrupt Enable
    const int UCSRB_UDRIE = 0x20; // USART Data Register Empty Interrupt Enable
    const int UCSRB_RXEN = 0x10; // Receiver Enable
    const int UCSRB_TXEN = 0x08; // Transmitter Enable
    const int UCSRB_UCSZ2 = 0x04; // Character Size
    const int UCSRB_RXB8 = 0x02; // Receive Data Bit 8
    const int UCSRB_TXB8 = 0x01; // Transmit Data Bit 8
    const int UCSRB_CFG_MASK = UCSRB_UCSZ2 | UCSRB_RXEN | UCSRB_TXEN;
    const int UCSRC_UMSEL1 = 0x80; // USART Mode Select 1
    const int UCSRC_UMSEL0 = 0x40; // USART Mode Select 0
    const int UCSRC_UMSEL_MASK = UCSRC_UMSEL1 | UCSRC_UMSEL0;
    const int UCSRC_UPM1 = 0x20; // Parity Mode 1
    const int UCSRC_UPM0 = 0x10; // Parity Mode 0
    const int UCSRC_USBS = 0x08; // Stop Bit Select
    const int UCSRC_UCSZ1 = 0x04; // Character Size
    const int UCSRC_UCSZ0 = 0x02; // Character Size
    const int UCSRC_UCPOL = 0x01; // Clock Polarity


    public static readonly UsartConfig Usart0Config = new UsartConfig
    {
        RxCompleteInterrupt = 0x24,
        DataRegisterEmptyInterrupt = 0x26,
        TxCompleteInterrupt = 0x28,
        UCSRA = 0xc0,
        UCSRB = 0xc1,
        UCSRC = 0xc2,
        UBRRL = 0xc4,
        UBRRH = 0xc5,
        UDR = 0xc6,
        RxdPort = 0x2b, // PORTD
        RxdPin = 0,
        TxdPort = 0x2b,
        TxdPin = 1,
        XckPort = 0x2b,
        XckPin = 4,
    };

    // ── ATmega2560 ──────────────────────────────────────────────────────────
    // Naming: Mega2560Usart<N>Config. Interrupt values are word indices (avr-libc vector number x 2).

    /// <summary>ATmega2560 USART0: registers 0xC0-0xC6; RX 0x32, UDRE 0x34, TX 0x36.</summary>
    public static readonly UsartConfig Mega2560Usart0Config = new UsartConfig
    {
        RxCompleteInterrupt = 0x32,
        DataRegisterEmptyInterrupt = 0x34,
        TxCompleteInterrupt = 0x36,
        UCSRA = 0xc0,
        UCSRB = 0xc1,
        UCSRC = 0xc2,
        UBRRL = 0xc4,
        UBRRH = 0xc5,
        UDR = 0xc6,
        RxdPort = 0x2e, // PORTE
        RxdPin = 0,
        TxdPort = 0x2e,
        TxdPin = 1,
        XckPort = 0x2e,
        XckPin = 2,
    };

    /// <summary>ATmega2560 USART1: registers 0xC8-0xCE; RX 0x48, UDRE 0x4A, TX 0x4C.</summary>
    public static readonly UsartConfig Mega2560Usart1Config = new UsartConfig
    {
        RxCompleteInterrupt = 0x48,
        DataRegisterEmptyInterrupt = 0x4a,
        TxCompleteInterrupt = 0x4c,
        UCSRA = 0xc8,
        UCSRB = 0xc9,
        UCSRC = 0xca,
        UBRRL = 0xcc,
        UBRRH = 0xcd,
        UDR = 0xce,
        RxdPort = 0x2b, // PORTD
        RxdPin = 2,
        TxdPort = 0x2b,
        TxdPin = 3,
        XckPort = 0x2b,
        XckPin = 5,
    };

    /// <summary>ATmega2560 USART2: registers 0xD0-0xD6; RX 0x66, UDRE 0x68, TX 0x6A.</summary>
    public static readonly UsartConfig Mega2560Usart2Config = new UsartConfig
    {
        RxCompleteInterrupt = 0x66,
        DataRegisterEmptyInterrupt = 0x68,
        TxCompleteInterrupt = 0x6a,
        UCSRA = 0xd0,
        UCSRB = 0xd1,
        UCSRC = 0xd2,
        UBRRL = 0xd4,
        UBRRH = 0xd5,
        UDR = 0xd6,
        RxdPort = 0x102, // PORTH
        RxdPin = 0,
        TxdPort = 0x102,
        TxdPin = 1,
        XckPort = 0x102,
        XckPin = 2,
    };

    /// <summary>ATmega2560 USART3: registers 0x130-0x136; RX 0x6C, UDRE 0x6E, TX 0x70.</summary>
    public static readonly UsartConfig Mega2560Usart3Config = new UsartConfig
    {
        RxCompleteInterrupt = 0x6c,
        DataRegisterEmptyInterrupt = 0x6e,
        TxCompleteInterrupt = 0x70,
        UCSRA = 0x130,
        UCSRB = 0x131,
        UCSRC = 0x132,
        UBRRL = 0x134,
        UBRRH = 0x135,
        UDR = 0x136,
        RxdPort = 0x105, // PORTJ
        RxdPin = 0,
        TxdPort = 0x105,
        TxdPin = 1,
        XckPort = 0x105,
        XckPin = 2,
    };

    public static Dictionary<int, int> RxMasks { get; } = new Dictionary<int, int>
    {
        { 5, 0x1f },
        { 6, 0x3f },
        { 7, 0x7f },
        { 8, 0xff },
        { 9, 0x1ff }, // 9-bit mode: preserve bit 8 (RXB8)
    };

    private readonly Cpu _cpu;
    // Frames take their time on this clock, which the sleep modes that stop clkI/O hold
    private readonly ClockGate _clock;

    /// <summary>The USART's clock, for the power reduction register (PRUSARTn).</summary>
    public ClockGate ClockGate => _clock;
    private readonly UsartConfig _config;

    /// <summary>
    /// The CPU frequency <see cref="BaudRate"/> is computed from: the constructor's value, which a board
    /// updates when CLKPR changes the clock. The bit timing is in cycles and does not depend on it.
    /// </summary>
    public uint FrequencyHz { get; set; }

    private bool _rxBusyValue = false;
    private readonly StringBuilder _lineBuffer = new StringBuilder();

    // The two-level receive FIFO (entry 0 is the head) and the receive shift register (datasheet, UDRn)
    private int _rxCount;
    private ushort _rxData0;
    private ushort _rxData1;
    private byte _rxStatus0;
    private byte _rxStatus1;
    private bool _rxShiftFull;
    private ushort _rxShiftData;
    private byte _rxShiftStatus;
    private bool _rxOverrun;
    private ClockEventHandle _rxFrameEndEvent;

    private readonly InterruptConfig _rxc;
    private readonly InterruptConfig _udre;
    private readonly InterruptConfig _txc;
    
    private int _cachedCyclesPerChar;
    private int _cachedRxMask;

    private readonly Action _txCompleteAction;
    // A byte waits in the buffer for the tick of txclk due then
    private readonly Action _txLoadAction;
    private ClockEventHandle _txLoadEvent;
    private bool _txLoadPending;
    // The byte in the buffer is to go out, the transmitter having been enabled with it there
    private bool _txCommitted;
    private ulong _txLoadDue;
    private ClockEventHandle _txFrameEndEvent;
    private bool _txShiftBusy;
    private ulong _txFrameEnd;
    private bool _txBufferFull;
    private ushort _txBuffer; // the byte written to UDR, with TXB8 as it was at the write in bit 8
    private ushort _txShift; // the frame in the transmit shift register
    private byte _spiRxByte;
    private readonly Action _rxCompleteAction;
    private ushort _incomingRxBuffer;
    private bool _incomingFrameError;
    private bool _incomingParityError;

    private int _cachedBitCycles;
    private GpioPort? _txdPort;
    private GpioPort? _rxdPort;
    private bool _txdDriven;
    private readonly Action _txEdgeAction;
    private ClockEventHandle _txEdgeEvent;
    private ulong _txFrameStart;
    // The wire from the start bit on, one bit per frame bit; the ones above the stop bits are the idle line
    private int _txFrame;
    private int _txBit;
    private readonly Action<bool> _rxdEdgeAction;
    private readonly Action _rxSampleAction;
    private ClockEventHandle _rxSampleEvent;
    private bool _rxPinFrame;
    // The baud rate generator, on _clock: its ticks are at _baudPhase + k (UBRR + 1), tick k numbered _baudIndex + k for
    // the dividers of txclk. _baudPhase is the cycle of the last UBRRnL write or reset, which loads the counter and is no
    // tick, or the tick where a UBRRnH write made the counter reload with a new value.
    private ulong _baudPhase;
    private ulong _baudIndex;
    private bool _baudPhaseIsTick;
    private ulong _rxFrameStart;
    private int _rxBit;
    private int _rxSample;
    private int _rxHighSamples;
    private int _rxPinData;
    private bool _rxParityBit;
    private GpioPort? _xckPort;
    private readonly Action _xckEdgeAction;
    private readonly Action<bool> _xckPinAction;
    private ClockEventHandle _xckEvent;
    private ulong _xckStart;
    private int _xckEdge;
    // A synchronous master's XCK runs on its own, an edge per tick of the baud rate generator; the next one is due then
    private bool _xckFree;
    private bool _xckLevel;
    private ulong _xckDue;
    private readonly Action _xckFreeAction;
    // The frame clocked on XCK, first bit in bit 0: how many bits are on TXD and how many were sampled
    private bool _shiftLoaded;
    private bool _shiftFromPin;
    private int _shiftFrame;
    private int _shiftLength;
    private int _shiftSetUp;
    private int _shiftSampled;
    private bool _sampleRxd;
    private readonly Func<byte, byte, ushort, byte, bool> _xckDdrWrite;

    public Action<byte>? OnByteTransmit { get; set; } = null;
    public Action<string>? OnLineTransmit { get; set; } = null;
    public Action? OnRxComplete { get; set; } = null;
    public Action? OnConfigurationChange { get; set; } = null;

    /// <summary>
    /// Called when a frame starts, with its data bits: the bits of the character size and,
    /// in 9-bit frames, TXB8 as bit 8.
    /// </summary>
    public Action<ushort>? OnFrameTransmit { get; set; } = null;

    /// <summary>
    /// Master SPI mode: called when a byte starts, with the byte sent; returns the byte the
    /// slave sends back. With no callback the byte is shifted in from RXD (MISO) when the
    /// pins are modelled, and reads 0xFF when they are not.
    /// </summary>
    public Func<byte, byte>? OnSpiTransfer { get; set; } = null;

    public bool RxBusy
    {
        get { return _rxBusyValue; }
    }

    public int CyclesPerChar
    {
        get
        {
            // Master SPI mode: eight data bits, no start, parity or stop bits (datasheet, USART in SPI Mode)
            var symbolsPerChar = MasterSpiMode ? 8 : 1 + BitsPerChar + StopBits + (ParityEnabled ? 1 : 0);
            return (UBRR + 1) * Multiplier * symbolsPerChar;
        }
    }

    public int UBRR
    {
        get { return _cpu.Mmio.Data[_config.UBRRL] | _cpu.Mmio.Data[_config.UBRRH] << 8; }
    }

    /// <summary>
    /// True when the USART is in synchronous mode (UMSEL1:0 = 01): master with XCK an output, slave
    /// with it an input. As a master the baud divisor is f/(2·(UBRR+1)) and the U2X bit is ignored.
    /// </summary>
    public bool SyncMode
    {
        get { return (_cpu.Mmio.Data[_config.UCSRC] & UCSRC_UMSEL_MASK) == UCSRC_UMSEL0; }
    }

    /// <summary>True when the USART is in master SPI mode (UMSEL1:0 = 11).</summary>
    public bool MasterSpiMode
    {
        get { return (_cpu.Mmio.Data[_config.UCSRC] & UCSRC_UMSEL_MASK) == UCSRC_UMSEL_MASK; }
    }

    /// <summary>Master SPI mode: the data order on the wire, from UDORD.</summary>
    public SpiDataOrder SpiDataOrder
    {
        get { return (_cpu.Mmio.Data[_config.UCSRC] & UCSRC_UCSZ1) != 0 ? SpiDataOrder.LsbFirst : SpiDataOrder.MsbFirst; }
    }

    /// <summary>Master SPI mode: the SPI mode 0 to 3, from UCPOL and UCPHA.</summary>
    public int SpiMode
    {
        get
        {
            var ucsrc = _cpu.Mmio.Data[_config.UCSRC];
            return ((ucsrc & UCSRC_UCPOL) != 0 ? 2 : 0) | ((ucsrc & UCSRC_UCSZ0) != 0 ? 1 : 0);
        }
    }

    public int Multiplier
    {
        get
        {
            // Synchronous and master SPI modes: fixed divisor of 2 (datasheet §19.3.1, USART in SPI Mode).
            // Async normal = 16, async double-speed (U2X) = 8.
            if (SyncMode || MasterSpiMode) return 2;
            return (_cpu.Mmio.Data[_config.UCSRA] & UCSRA_U2X) != 0 ? 8 : 16;
        }
    }

    public bool RxEnable
    {
        get { return (_cpu.Mmio.Data[_config.UCSRB] & UCSRB_RXEN) != 0; }
    }

    public bool TxEnable
    {
        get { return (_cpu.Mmio.Data[_config.UCSRB] & UCSRB_TXEN) != 0; }
    }

    public long BaudRate
    {
        get { return FrequencyHz / (Multiplier * (1 + UBRR)); }
    }

    public int BitsPerChar
    {
        get
        {
            if (MasterSpiMode) return 8;
            var ucsz = ((_cpu.Mmio.Data[_config.UCSRC] & (UCSRC_UCSZ1 | UCSRC_UCSZ0)) >> 1) |
                       (_cpu.Mmio.Data[_config.UCSRB] & UCSRB_UCSZ2);
            switch (ucsz)
            {
                case 0:
                    return 5;
                case 1:
                    return 6;
                case 2:
                    return 7;
                case 3:
                    return 8;
                default: // 4..6 are reserved
                case 7:
                    return 9;
            }
        }
    }

    public int StopBits
    {
        get { return (_cpu.Mmio.Data[_config.UCSRC] & UCSRC_USBS) != 0 ? 2 : 1; }
    }

    public bool ParityEnabled
    {
        get { return (_cpu.Mmio.Data[_config.UCSRC] & UCSRC_UPM1) != 0; }
    }

    public bool ParityOdd
    {
        get { return (_cpu.Mmio.Data[_config.UCSRC] & UCSRC_UPM0) != 0; }
    }

    public UsartPeripheral(Cpu cpu, UsartConfig config, uint freqHz)
    {
        _cpu = cpu;
        _config = config;
        FrequencyHz = freqHz;
        _clock = cpu.CreateClockGate(ClockKind.Io);

        _rxc = new InterruptConfig(
            address: _config.RxCompleteInterrupt,
            flagRegister: _config.UCSRA,
            flagMask: UCSRA_RXC,
            enableRegister: _config.UCSRB,
            enableMask: UCSRB_RXCIE,
            constant: true
        );

        _udre = new InterruptConfig(
            address: _config.DataRegisterEmptyInterrupt,
            flagRegister: _config.UCSRA,
            flagMask: UCSRA_UDRE,
            enableRegister: _config.UCSRB,
            enableMask: UCSRB_UDRIE,
            // A level: requested for as long as UDRE is set, and only a write to UDR clears it (19.6.3)
            constant: true
        );

        _txc = new InterruptConfig(
            address: _config.TxCompleteInterrupt,
            flagRegister: _config.UCSRA,
            flagMask: UCSRA_TXC,
            enableRegister: _config.UCSRB,
            enableMask: UCSRB_TXCIE
        );
        
        _txCompleteAction = TxFrameEnd;
        _txLoadAction = TxLoad;
        _txEdgeAction = TxEdge;
        _rxdEdgeAction = RxdEdge;
        _rxSampleAction = RxSample;
        _xckEdgeAction = XckEdge;
        _xckFreeAction = FreeXckEdge;
        _xckPinAction = XckPinEdge;
        _xckLineAction = ServeXckLine;
        _xckDdrWrite = (value, oldValue, _, mask) =>
        {
            if (((value ^ oldValue) & mask & (1 << _config.XckPin)) == 0) return false;
            // DDR_XCKn selects between xcko and xcki in synchronous mode (Figure 20-2)
            if (SyncMode) UpdateXck();
            ClockSourceChanged();
            // XCK is an ordinary pin in asynchronous mode ("The XCKn pin is only active when using synchronous mode")
            if (SyncMode || MasterSpiMode) ReloadTransmitter();
            return false;
        };

        _rxCompleteAction = () =>
        {
            _rxBusyValue = false;
            RxFrameEnd(_incomingRxBuffer, _incomingFrameError, _incomingParityError);
        };
        
        Reset();
        UpdateCalculatedValues();
        cpu.OnPeripheralReset += () =>
        {
            Reset();
            UpdateCalculatedValues();
        };
        
        // "The current state of the peripheral is frozen and the I/O registers can not be read or written" (Power
        // Reduction Register): with PRUSARTn set a write changes nothing and a read takes nothing from the FIFO
        cpu.Mmio.RegisterWrite(_config.UCSRA, (value, oldValue, _, _) =>
        {
            if (_clock.PowerReduced) return true;
            // RXC, TXC, UDRE, FE, DOR and UPE are read-only to firmware (datasheet 19.10.2),
            // so a write to UCSRA leaves them as they were. Only U2X and MPCM are writable.
            // TXC is the one flag a write can affect, and only by writing a ONE to it, which
            // ClearInterruptByFlag does below; writing a zero to TXC leaves it alone.
            //
            // Clearing them here instead is what upstream avr8js does, and it is the cause of
            // wokwi/avr8js#158: a second Serial.begin() writes UCSRA to set U2X, UDRE goes to
            // zero, and the following UCSRB write does not put it back because TXEN is already
            // set. Every later `while (!(UCSRA & UDRE))` then spins forever.
            _cpu.Mmio.Data[_config.UCSRA] = (byte)(
                (oldValue & UCSRA_READ_ONLY_MASK) | (value & (UCSRA_MPCM | UCSRA_U2X)));
            UpdateCalculatedValues();
            _cpu.ClearInterruptByFlag(_txc, value);
            if ((value & UCSRA_CFG_MASK) != (oldValue & UCSRA_CFG_MASK))
            {
                // U2Xn changes the divider of txclk: a byte waiting for its tick waits for one of the new clock
                ReloadTransmitter();
                OnConfigurationChange?.Invoke();
            }

            return true;
        });

        cpu.Mmio.RegisterWrite(_config.UCSRB, (value, oldValue, _, _) =>
        {
            if (_clock.PowerReduced) return true;
            _cpu.UpdateInterruptEnable(_rxc, value);
            _cpu.UpdateInterruptEnable(_udre, value);
            _cpu.UpdateInterruptEnable(_txc, value);
            value = (byte)((value & ~UCSRB_RXB8) | (oldValue & UCSRB_RXB8));

            _cpu.Mmio.Data[_config.UCSRB] = value;
            UpdateCalculatedValues();

            // Disabling the receiver (RXEN 1->0) is immediate: it flushes the receive buffer and RXC,
            // and a frame on its way is lost (datasheet, Disabling the Receiver). Other UCSRB writes (e.g. toggling
            // UDRIE) must keep a pending RXC.
            if ((value & UCSRB_RXEN) == 0 && (oldValue & UCSRB_RXEN) != 0)
            {
                FlushReceiver();
            }

            if (((value ^ oldValue) & (UCSRB_RXEN | UCSRB_TXEN)) != 0)
            {
                UpdatePins();
            }

            if ((value & UCSRB_TXEN) != 0 && (oldValue & UCSRB_TXEN) == 0)
            {
                // A byte written while the transmitter was off goes out now (datasheet, UDRn)
                if (!_txBufferFull) _cpu.SetInterruptFlag(_udre);
                KickTransmitter();
            }

            if ((value & UCSRB_CFG_MASK) != (oldValue & UCSRB_CFG_MASK))
            {
                OnConfigurationChange?.Invoke();
            }

            return true;
        });

        cpu.Mmio.RegisterWrite(_config.UCSRC, (value, oldValue, _, _) =>
        {
            if (_clock.PowerReduced) return true;
            _cpu.Mmio.Data[_config.UCSRC] = value;
            UpdateCalculatedValues();
            // The figure does not say how xcko follows a change of UCPOL: the clock starts again at the new idle level
            if (((value ^ oldValue) & UCSRC_UCPOL) != 0) _xckFree = false;
            UpdateXck();
            if (((value ^ oldValue) & UCSRC_UMSEL_MASK) != 0)
            {
                // A frame half received in the old mode is dropped: the new one recovers bits its own way
                StopRxdFrame();
                ClockSourceChanged();
                ReloadTransmitter();
                // "the receiver error status flags (FE, DOR, and PE) are not in use and is always read as zero" in master
                // SPI mode (Transmitter and Receiver Flags and Interrupts): they show what the mode says from the write on.
                // Leaving the mode, those of a frame still unread read again: a choice, as the sentence speaks of the mode
                // and the FIFO keeps them with the frame (Receiving Frames with 9 Data Bits). Synchronous mode has no such
                // sentence and keeps them.
                UpdateRxStatus();
            }
            OnConfigurationChange?.Invoke();
            return true;
        });

        _cpu.Mmio.RegisterRead(_config.UDR, _ =>
        {
            if (_rxCount == 0) return 0;
            var result = _rxData0 & _cachedRxMask & 0xFF;
            if (_clock.PowerReduced) return (byte)result;
            _rxData0 = _rxData1;
            _rxStatus0 = _rxStatus1;
            _rxCount--;
            RxShiftToBuffer();
            UpdateRxStatus();
            return (byte)result;
        });

        cpu.Mmio.RegisterWrite(_config.UDR, (value, _, _, _) =>
        {
            if (_clock.PowerReduced) return true;
            // TXCn stays as it is: "automatically cleared when a transmit complete interrupt is executed, or it can be
            // cleared by writing a one to its bit location" (Transmitter Flags and Interrupts)
            // Written while UDRE is clear: ignored by the transmitter (19.10.1)
            if (_txBufferFull) return false;
            _txBuffer = (ushort)(value | (_cpu.Mmio.Data[_config.UCSRB] & UCSRB_TXB8) << 8);
            _txBufferFull = true;
            // UDRE is "cleared when the transmit buffer contains data to be transmitted that has not yet been moved into
            // the Shift Register" (Transmitter Flags and Interrupts). The transmitter stays on until its frames are out,
            // even with TXEN cleared (Disabling the Transmitter); when it is off, the byte waits in the buffer (UDRn).
            _cpu.ClearInterrupt(_udre);
            KickTransmitter();
            return false;
        });

        cpu.Mmio.RegisterWrite(_config.UBRRH, (value, _, _, _) =>
        {
            if (_clock.PowerReduced) return true;
            // Bits 15:12 are reserved and read-only: "a 12-bit register" (UBRRnL and UBRRnH)
            // The down-counter "is loaded with the UBRRn value each time the counter has counted down to zero or when the
            // UBRRnL Register is written" (Internal Clock Generation): the count in progress runs out at the old value,
            // and the ticks after it are spaced by the new one
            if (Landing >= _baudPhase)
            {
                var k = BaudTicksTo(Landing);
                _baudPhase += k * (ulong)(UBRR + 1);
                _baudIndex += k;
                _baudPhaseIsTick = true;
            }
            _cpu.Mmio.Data[_config.UBRRH] = (byte)(value & 0x0F);
            UpdateCalculatedValues();
            ReloadTransmitter();
            OnConfigurationChange?.Invoke();
            return true;
        });

        cpu.Mmio.RegisterWrite(_config.UBRRL, (value, _, _, _) =>
        {
            if (_clock.PowerReduced) return true;
            // The down-counter "is loaded with the UBRRn value each time the counter has counted down to zero or
            // when the UBRRnL Register is written" (Internal Clock Generation - The Baud Rate Generator)
            RestartBaudCount();
            _cpu.Mmio.Data[_config.UBRRL] = value;
            UpdateCalculatedValues();
            if (_xckFree) ScheduleFreeXck(_baudPhase + (ulong)(UBRR + 1));
            ReloadTransmitter();
            OnConfigurationChange?.Invoke();
            return true;
        });
    }
    
    private void TxFrameEnd()
    {
        _shiftLoaded = false;
        // Master SPI mode: the byte clocked in from the slave is complete with the byte sent
        if (MasterSpiMode && RxEnable) RxFrameEnd(_spiRxByte, false, false);

        if (!_txBufferFull)
        {
            _txShiftBusy = false;
            // Master SPI mode: "When a complete frame is transmitted, a new frame can directly follow it, or the
            // communication line can be set to an idle (high) state" (Frame Formats), the pin control logic being
            // "identical in both modes of operation" (Overview). TXD returns high at the end of the frame, on the edge
            // that would set up the next frame's first bit (Figure 21-1), and only when no frame follows.
            if (MasterSpiMode && _txdDriven) _txdPort!.SetAlternateValue(_config.TxdPin, true);
            _cpu.SetInterruptFlag(_txc);
            // A transmitter disabled during the frame lets go of TXD now (datasheet, Disabling the Transmitter)
            if (_txdDriven && !TxEnable) UpdatePins();
            return;
        }

        // The next frame starts when this one ended, which may be a few cycles before now
        StartShift(_txFrameEnd);
        _cpu.SetInterruptFlag(_udre);
    }

    // A byte in the buffer of an idle transmitter moves to the shift register on the next tick of txclk, the clock
    // the transmitter runs on: "The Transmitter divides the baud rate generator clock output by 2, 8 or 16 depending
    // on mode" (Internal Clock Generation, Figure 20-2). For a synchronous master that divider is the one that drives
    // XCK, and its ticks are the leading edges, where ShiftEdge loads the byte; a slave shifts on the edges it sees,
    // so its byte goes to the shift register at once and waits for them there.
    private void KickTransmitter()
    {
        // A byte in the buffer goes once the transmitter has been enabled with it there, TXEN cleared or not since: "The
        // disabling of the Transmitter ... will not become effective until ongoing and pending transmissions are
        // completed, i.e., when the Transmit Shift Register and Transmit Buffer Register do not contain data to be
        // transmitted" (Disabling the Transmitter)
        if (_txBufferFull && TxEnable) _txCommitted = true;
        if (!_txBufferFull || _txShiftBusy || _txLoadPending || !_txCommitted || _xckFree) return;
        if (_xckPort != null && (SyncMode || MasterSpiMode) && !_xckPort.IsDdrOutput(_config.XckPin))
        {
            StartShift(Landing);
            _cpu.SetInterruptFlag(_udre);
            return;
        }
        // By the rule, a write counts from its landing, the end of its cycle: the byte goes with the first tick at or
        // after it, so a tick at the start of the write's own cycle has gone by. The landing of a UBRRnL write is no
        // tick: "A clock is generated each time the counter reaches zero", and the write only loads it (Internal Clock
        // Generation).
        var due = NextBaudTick(Landing, Multiplier);
        var wait = due - _clock.Cycles;
        _txLoadDue = due;
        if (wait == 0)
        {
            TxLoad();
            return;
        }
        _txLoadPending = true;
        _txLoadEvent = _cpu.ScheduleClockEvent(_txLoadAction, (int)wait, _clock);
    }

    // The cycle of the USART's clock an access lands on (Cpu.EventCycle): the end of an instruction's write cycle, the
    // cycle of a host's write or of a clock event
    private ulong Landing => (ulong)((long)_clock.Cycles + ((long)_cpu.EventCycle - (long)_cpu.Cycles));

    // A clock event on the cycle of the USART's clock it is due on. A callback served after the instruction that was
    // running when it fell due may find that cycle passed for the next event it schedules: that one is then served with the
    // others due, at once, with Cpu.EventCycle its own cycle, so what the USART does does not follow the instructions.
    private ClockEventHandle At(Action action, ulong due)
    {
        var now = _clock.Cycles;
        if (due > now || !_clock.Running) return _cpu.ScheduleClockEvent(action, due > now ? (int)(due - now) : 1, _clock);
        return _cpu.ScheduleClockEventAt(action, _cpu.Cycles - (now - due));
    }

    private void RestartBaudCount()
    {
        // The down-counter is loaded where the UBRRnL write lands
        _baudPhase = Landing;
        _baudIndex = 0;
        _baudPhaseIsTick = false;
    }

    // How many periods of the current UBRR from _baudPhase to the first tick at or after now
    private ulong BaudTicksTo(ulong now)
    {
        if (now <= _baudPhase) return _baudPhaseIsTick ? 0UL : 1UL;
        var p = (ulong)(UBRR + 1);
        return (now - _baudPhase + p - 1) / p;
    }

    // The first tick at or after now whose number is a multiple of the divider: "A clock is generated each time the
    // counter reaches zero" (Internal Clock Generation), and txclk is that clock divided by 2, 8 or 16. A choice, as the
    // datasheet does not say how the divider is phased: it counts from the last UBRRnL write, and goes on through
    // reloads by UBRRnH writes and changes of U2Xn.
    private ulong NextBaudTick(ulong now, int divider)
    {
        var k = BaudTicksTo(now);
        var d = (ulong)divider;
        k += (d - (_baudIndex + k) % d) % d;
        return _baudPhase + k * (ulong)(UBRR + 1);
    }

    // The clock of a byte waiting in the buffer changed (mode, XCK direction in a synchronous mode, UBRRnL, U2Xn): it
    // waits for the new one
    private void ReloadTransmitter()
    {
        if (_txLoadPending)
        {
            _cpu.CancelClockEvent(_txLoadEvent);
            _txLoadPending = false;
        }
        KickTransmitter();
    }

    private void TxLoad()
    {
        _txLoadPending = false;
        if (!_txBufferFull || _txShiftBusy) return;
        StartShift(_txLoadDue);
        _cpu.SetInterruptFlag(_udre);
    }

    private void StartShift(ulong start)
    {
        _txCommitted = false;
        _txShiftBusy = true;
        _txBufferFull = false;
        _txShift = _txBuffer;
        ClockShift(start, true);
    }

    // Puts the frame of the shift register on its clock source: edges on XCK for a slave, the baud rate generator otherwise
    private void ClockShift(ulong start, bool announce)
    {
        _txFrameEnd = start + (ulong)_cachedCyclesPerChar;
        var xck = _xckPort != null && (SyncMode || MasterSpiMode);
        // "The Data Direction Register for the XCKn pin (DDR_XCKn) controls whether the clock source is internal
        // (Master mode) or external (Slave mode)" (Clock Generation): a slave's frame waits for edges on XCK, and a
        // synchronous master's for those of its own running clock
        if (xck && (_xckFree || !_xckPort!.IsDdrOutput(_config.XckPin)))
        {
            if (announce) StartFrame(_txShift);
            LoadShift(_txShift, true);
            return;
        }

        _txFrameEndEvent = _cpu.ScheduleClockEvent(_txCompleteAction, (int)((long)_txFrameEnd - (long)_clock.Cycles), _clock);
        if (_txdDriven && !xck && _txdPort!.HasListeners) StartTxdFrame(start, _txShift);
        if (announce) StartFrame(_txShift);
        // Master SPI mode clocks XCK bit by bit while a host watches the port, or while its receiver needs the samples of RXD
        if (xck && (_xckPort!.HasListeners || (_txdPort?.HasListeners ?? false) || (_rxdPort?.HasListeners ?? false) ||
                    (RxEnable && OnSpiTransfer == null)))
        {
            LoadShift(_txShift, false);
            StartXck(start);
        }
    }

    // The datasheet does not say what becomes of a frame in the shift register when the mode or the direction of XCK
    // changes ("be sure that there are no ongoing transmissions", USART Initialization). A frame waiting for edges on
    // XCK goes out on the new clock source instead, so that the transmitter does not wait for good; a frame on the
    // baud rate generator ends on it.
    private void ClockSourceChanged()
    {
        if (!_shiftLoaded || !_shiftFromPin || _xckFree) return;
        if (_xckPort != null && (SyncMode || MasterSpiMode) && !_xckPort.IsDdrOutput(_config.XckPin)) return;
        _shiftLoaded = false;
        ClockShift(Landing, false);
    }

    private void StartFrame(ushort frame)
    {
        var value = (byte)frame;
        OnByteTransmit?.Invoke(value);
        OnFrameTransmit?.Invoke((ushort)(frame & _cachedRxMask));
        if (MasterSpiMode)
        {
            RxStartBit();
            _spiRxByte = OnSpiTransfer?.Invoke(value) ?? 0xFF;
        }

        if (OnLineTransmit == null) return;
        var ch = (char)value;
        if (ch == '\n')
        {
            OnLineTransmit(_lineBuffer.ToString());
            _lineBuffer.Clear();
        }
        else
        {
            _lineBuffer.Append(ch);
        }
    }

    private void UpdateCalculatedValues()
    {
        _cachedRxMask = RxMasks.GetValueOrDefault(BitsPerChar, 0xff);
        _cachedCyclesPerChar = CyclesPerChar;
        _cachedBitCycles = (UBRR + 1) * Multiplier;
    }

    // TXD is an output driven by the transmitter while it is enabled or still sending; RXD an input while the
    // receiver is enabled (datasheet, Alternate Functions of Port D)
    private void UpdatePins()
    {
        if (_config.TxdPort != 0)
        {
            _txdPort ??= _cpu.GpioByPort.GetValueOrDefault(_config.TxdPort);
            var drive = TxEnable || _txShiftBusy || _txCommitted;
            if (_txdPort != null && drive != _txdDriven)
            {
                _txdDriven = drive;
                var pin = (byte)(1 << _config.TxdPin);
                _cpu.CancelClockEvent(_txEdgeEvent);
                _txdPort.SetAlternateValue(_config.TxdPin, true);
                var driven = drive ? pin : (byte)0;
                _txdPort.OverridePins(pin, driven, driven, driven);
            }
        }

        if (_config.RxdPort != 0)
        {
            if (_rxdPort == null)
            {
                _rxdPort = _cpu.GpioByPort.GetValueOrDefault(_config.RxdPort);
                _rxdPort?.AddPeripheralInput(_config.RxdPin, _rxdEdgeAction);
            }
            if (_rxdPort != null)
            {
                var pin = (byte)(1 << _config.RxdPin);
                _rxdPort.OverridePins(pin, RxEnable ? pin : (byte)0, 0, 0);
            }
        }
    }

    // The frame in the order of the wire, first bit in bit 0: start bit, data, parity and stop bits, or in master SPI
    // mode the eight data bits in the order UDORD gives
    private int WireFrame(ushort value, out int length)
    {
        if (MasterSpiMode)
        {
            length = 8;
            if (SpiDataOrder == SpiDataOrder.LsbFirst) return (byte)value;
            var reversed = 0;
            for (var i = 0; i < 8; i++)
            {
                if ((value & (0x80 >> i)) != 0) reversed |= 1 << i;
            }
            return reversed;
        }

        var bits = BitsPerChar;
        var data = value & ((1 << bits) - 1);
        var frame = data << 1;
        length = 1 + bits;
        if (ParityEnabled)
        {
            var parity = (System.Numerics.BitOperations.PopCount((uint)data) & 1) ^ (ParityOdd ? 1 : 0);
            frame |= parity << length;
            length++;
        }
        var stopBits = StopBits;
        frame |= ((1 << stopBits) - 1) << length;
        length += stopBits;
        return frame;
    }

    private void StartTxdFrame(ulong start, ushort value)
    {
        _txFrame = WireFrame(value, out var length) | -1 << length;
        _txBit = 0;
        _txFrameStart = start;
        _cpu.CancelClockEvent(_txEdgeEvent);
        TxEdge();
    }

    private void TxEdge()
    {
        var level = (_txFrame >> _txBit) & 1;
        _txdPort!.SetAlternateValue(_config.TxdPin, level != 0);
        if (_txFrame >> _txBit == -1) return;
        var next = _txBit + 1;
        while (((_txFrame >> next) & 1) == level) next++;
        _txBit = next;
        var due = _txFrameStart + (ulong)(next * _cachedBitCycles);
        _txEdgeEvent = At(_txEdgeAction, due);
    }

    // A falling edge on RXD starts a frame. "Sample 1 denote[s] the first zero-sample" (datasheet, Asynchronous Clock
    // Recovery): the next tick of the baud rate generator, which the receiver uses directly, up to one sample late.
    private void RxdEdge(bool level)
    {
        if (level || _rxPinFrame || _rxBusyValue || !RxEnable || !_clock.Running || SyncMode || MasterSpiMode) return;
        _rxPinFrame = true;
        _rxBusyValue = true;
        _rxFrameStart = NextBaudTick(Landing, 1);
        _rxBit = 0;
        _rxSample = 0;
        _rxHighSamples = 0;
        _rxPinData = 0;
        ScheduleRxSample();
    }

    // Samples 8, 9 and 10 of 16 (4, 5 and 6 of 8 with U2X) of each bit decide its level by majority (datasheet, Asynchronous Data Recovery)
    private void ScheduleRxSample()
    {
        var samplesPerBit = Multiplier;
        var sample = _rxBit * samplesPerBit + samplesPerBit / 2 - 1 + _rxSample;
        var due = _rxFrameStart + (ulong)(sample * (UBRR + 1));
        _rxSampleEvent = At(_rxSampleAction, due);
    }

    private void RxSample()
    {
        if (_rxdPort!.ReadPin(_config.RxdPin)) _rxHighSamples++;
        if (++_rxSample < 3)
        {
            ScheduleRxSample();
            return;
        }

        var bit = _rxHighSamples >= 2;
        _rxSample = 0;
        _rxHighSamples = 0;
        if (RxBit(bit)) ScheduleRxSample();
    }

    // One bit of a frame on RXD, from the start bit on; false when the frame is over
    private bool RxBit(bool bit)
    {
        var bits = BitsPerChar;
        if (_rxBit == 0)
        {
            // A start bit that reads high is a noise spike: wait for the next falling edge
            if (bit)
            {
                StopRxdFrame();
                return false;
            }
            RxStartBit();
        }
        else if (_rxBit <= bits)
        {
            if (bit) _rxPinData |= 1 << (_rxBit - 1);
        }
        else if (ParityEnabled && _rxBit == bits + 1)
        {
            _rxParityBit = bit;
        }
        else
        {
            // Only the first stop bit is sampled, and a low one is a frame error
            var parity = ((System.Numerics.BitOperations.PopCount((uint)_rxPinData) & 1) ^ (ParityOdd ? 1 : 0)) != 0;
            StopRxdFrame();
            RxFrameEnd((ushort)_rxPinData, !bit, ParityEnabled && _rxParityBit != parity);
            return false;
        }

        _rxBit++;
        return true;
    }

    // Synchronous mode: "Each bit that follows the start bit will be sampled at the baud rate or XCKn clock"
    // (Receiving Frames with 5 to 8 Data Bits), one sample a bit, on the edge UCPOL gives
    private void SyncReceive(bool bit)
    {
        if (!_rxPinFrame)
        {
            if (bit || _rxBusyValue) return;
            _rxPinFrame = true;
            _rxBusyValue = true;
            _rxBit = 0;
            _rxPinData = 0;
        }
        RxBit(bit);
    }

    // XCK: in synchronous and master SPI mode the USART sets its level and DDR_XCKn its direction (PVOE = UMSEL,
    // DDOE = 0 in Alternate Functions of Port D); it idles at UCPOL, so the first edge of a bit is its leading edge
    private void UpdateXck()
    {
        if (_config.XckPort == 0) return;
        if (_xckPort == null)
        {
            _xckPort = _cpu.GpioByPort.GetValueOrDefault(_config.XckPort);
            if (_xckPort == null) return;
            _xckPort.AddPeripheralInput(_config.XckPin, _xckPinAction);
            // DDRx is the address below PORTx on these chips; the port's own hook has stored the value by now
            _cpu.Mmio.RegisterWrite((ushort)(_config.XckPort - 1), _xckDdrWrite);
        }
        // Figure 20-2: xcko comes from the baud rate generator whenever UMSELn selects synchronous mode and DDR_XCKn
        // makes XCK an output, whatever the transmitter and the receiver do. A rewrite of UCSRnC leaves it running.
        var free = SyncMode && _xckPort.IsDdrOutput(_config.XckPin);
        if (free && _xckFree) return;
        _xckFree = free;
        var pin = (byte)(1 << _config.XckPin);
        _cpu.CancelClockEvent(_xckEvent);
        _xckLevel = XckIdleHigh;
        _xckPort.SetAlternateValue(_config.XckPin, _xckLevel);
        _xckPort.OverridePins(pin, 0, 0, SyncMode || MasterSpiMode ? pin : (byte)0);
        if (!free) return;
        // The first edge on the next tick of the baud rate generator; the level XCK starts from is not given
        // From the landing of the write that selects the mode or makes XCK an output: a tick on it comes after the write
        var next = NextBaudTick(Landing, 1);
        ScheduleFreeXck(next > _clock.Cycles ? next : next + (ulong)(UBRR + 1));
    }

    private void ScheduleFreeXck(ulong due)
    {
        _cpu.CancelClockEvent(_xckEvent);
        _xckDue = due;
        _xckEvent = At(_xckFreeAction, due);
    }

    // "The down-counter ... is loaded with the UBRRn value each time the counter has counted down to zero" (The Baud
    // Rate Generator): the half period after this edge is the UBRR of now
    private void FreeXckEdge()
    {
        _xckLevel = !_xckLevel;
        _xckPort!.SetAlternateValue(_config.XckPin, _xckLevel);
        ScheduleFreeXck(_xckDue + (ulong)(UBRR + 1));
        // Synchronous mode changes data on the leading edge, the one away from the UCPOL level (Figure 20-3)
        ShiftEdge(_xckLevel != XckIdleHigh);
    }

    private bool XckIdleHigh => (_cpu.Mmio.Data[_config.UCSRC] & UCSRC_UCPOL) != 0;

    // Synchronous mode changes data on the leading edge (Table 20-12); master SPI mode does with UCPHA set (Table 21-2)
    private bool SetUpOnLeadingEdge => SyncMode || (_cpu.Mmio.Data[_config.UCSRC] & UCSRC_UCSZ0) != 0;

    private void LoadShift(ushort value, bool fromPin)
    {
        _shiftFrame = WireFrame(value, out _shiftLength);
        _shiftSetUp = 0;
        _shiftSampled = 0;
        _shiftLoaded = true;
        _shiftFromPin = fromPin;
        if (MasterSpiMode)
        {
            _sampleRxd = fromPin || OnSpiTransfer == null;
            if (_sampleRxd) _spiRxByte = 0;
        }
        // UCPHA = 0: the first bit is on TXD before the first edge samples it
        if (!SetUpOnLeadingEdge) ShiftEdge(true);
    }

    // The master's clock: a half period of UBRR + 1 cycles, so a bit takes 2 (UBRR + 1) (Table 20-1, Synchronous Master mode)
    private void StartXck(ulong start)
    {
        _cpu.CancelClockEvent(_xckEvent);
        _xckStart = start;
        _xckEdge = 0;
        _xckPort!.SetAlternateValue(_config.XckPin, XckIdleHigh);
        if (!SetUpOnLeadingEdge) ScheduleXckEdge();
        else XckEdge();
    }

    // Edge 2n is the leading edge of bit n: at the start of the bit when data changes on it, in mid-bit otherwise
    private void ScheduleXckEdge()
    {
        var halfBits = SetUpOnLeadingEdge ? _xckEdge : _xckEdge + 1;
        _xckEvent = At(_xckEdgeAction, _xckStart + (ulong)(halfBits * (UBRR + 1)));
    }

    private void XckEdge()
    {
        // One edge an event, each on its own cycle (see At)
        var leading = (_xckEdge & 1) == 0;
        _xckPort!.SetAlternateValue(_config.XckPin, leading != XckIdleHigh);
        ShiftEdge(leading == SetUpOnLeadingEdge);
        if (++_xckEdge == 2 * _shiftLength) return;
        ScheduleXckEdge();
    }

    // A slave shifts on the edges it sees on XCK. "External clock input from the XCKn pin is sampled by a
    // synchronization register ... then pass through an edge detector before it can be used by the Transmitter and
    // Receiver. This process introduces a two CPU clock period delay" (External Clock). A level that reaches the pin at
    // the start of cycle t reads in PINx from t + 1, the output of the synchronisation register (Figure 20-2: Sync
    // Register, then Edge Detector); the edge detector adds a clock, so the shift registers act on it at t + 2. Edges
    // closer together than that each count, in order, on their own cycle; above fosc / 4 the model is outside the
    // datasheet's limit. Master SPI mode supports "only internal clock generation": an external edge there is taken at
    // once, as before.
    private void XckPinEdge(bool level)
    {
        if (!(SyncMode || MasterSpiMode) || !_clock.Running || _xckPort!.IsDdrOutput(_config.XckPin)) return;
        var setUp = (level != XckIdleHigh) == SetUpOnLeadingEdge;
        if (!SyncMode)
        {
            ShiftEdge(setUp, RxdLevel);
            return;
        }
        // A choice, as the text does not settle it: the receiver takes the level RXD had when the edge was on the pin.
        // Figure 20-1 draws sync logic on XCK only, while 20.3.1 runs RxDn through the recovery units with 2 states in
        // synchronous mode, whose delay is not given; data and clock delayed alike keep a sender that changes data on
        // the other edge correct at every legal rate.
        // The edge is dated from Cpu.EventCycle, the cycle the level is at the pin from: for a level from outside, and for
        // a PORT write that moves an input XCK through its pull-up (its landing, PINx from one cycle later, Figure 14-4).
        var due = Landing + XckEdgeDelay;
        // shortcut: more than eight edges within two cycles is far above fosc / 4; the oldest arrives early to make room
        if (_xckLineCount == XckLineCapacity) XckLineArrive();
        var tail = (_xckLineHead + _xckLineCount) & (XckLineCapacity - 1);
        _xckLineDue[tail] = due;
        _xckLineSetUp[tail] = setUp;
        _xckLineRxd[tail] = RxdLevel;
        if (++_xckLineCount == 1)
            _xckLineEvent = At(_xckLineAction, due);
    }

    // From the pin to the shift registers: one clock to PINx (the synchronisation register), one in the edge detector
    private const ulong XckEdgeDelay = 2;
    private const int XckLineCapacity = 8;
    private readonly ulong[] _xckLineDue = new ulong[XckLineCapacity];
    private readonly bool[] _xckLineSetUp = new bool[XckLineCapacity];
    private readonly bool[] _xckLineRxd = new bool[XckLineCapacity];
    private int _xckLineHead;
    private int _xckLineCount;
    private ClockEventHandle _xckLineEvent;
    private readonly Action _xckLineAction;

    // One clock event serves the edges on their way, without allocating per edge
    private void ServeXckLine()
    {
        // The edges due by this event's own cycle, not by the cycle it is served in: a later one has an event of its own
        var now = Landing;
        while (_xckLineCount > 0 && _xckLineDue[_xckLineHead] <= now) XckLineArrive();
        if (_xckLineCount > 0)
            _xckLineEvent = At(_xckLineAction, _xckLineDue[_xckLineHead]);
    }

    private void XckLineArrive()
    {
        var setUp = _xckLineSetUp[_xckLineHead];
        var rxd = _xckLineRxd[_xckLineHead];
        _xckLineHead = (_xckLineHead + 1) & (XckLineCapacity - 1);
        _xckLineCount--;
        // Still a synchronous slave when the edge comes out of the edge detector
        if (SyncMode && !_xckPort!.IsDdrOutput(_config.XckPin)) ShiftEdge(setUp, rxd);
    }

    private void ClearXckLine()
    {
        _cpu.CancelClockEvent(_xckLineEvent);
        _xckLineCount = 0;
    }

    private bool RxdLevel => _rxdPort != null && _rxdPort.ReadPin(_config.RxdPin);

    private void ShiftEdge(bool setUp) => ShiftEdge(setUp, RxdLevel);

    // "Data input (on RxDn) is sampled at the opposite XCKn clock edge of the edge the data output (TxDn) is changed"
    // (Synchronous Clock Operation)
    private void ShiftEdge(bool setUp, bool rxd)
    {
        if (setUp)
        {
            // A synchronous master's frame has been "shifted out" (TXCn) when its last stop bit is over, on the edge
            // that would set up the next bit; the next frame starts on that edge
            if (_xckFree && _shiftLoaded && _shiftFromPin && _shiftSampled == _shiftLength)
            {
                _txFrameEnd = Landing;
                TxFrameEnd();
            }
            // An idle synchronous master takes a byte from the buffer on this tick of txclk
            else if (_xckFree && !_txShiftBusy && _txBufferFull && (TxEnable || _txCommitted))
            {
                StartShift(Landing);
                _cpu.SetInterruptFlag(_udre);
            }
            if (!_shiftLoaded || _shiftSetUp == _shiftLength) return;
            var high = ((_shiftFrame >> _shiftSetUp++) & 1) != 0;
            _txdPort?.SetAlternateValue(_config.TxdPin, high);
            return;
        }

        if (!MasterSpiMode && RxEnable) SyncReceive(rxd);
        // A frame loaded while XCK was in mid-bit starts at the next edge that sets data up
        if (!_shiftLoaded || _shiftSampled == _shiftSetUp) return;
        if (MasterSpiMode && _sampleRxd && rxd)
        {
            _spiRxByte |= (byte)(SpiDataOrder == SpiDataOrder.LsbFirst ? 1 << _shiftSampled : 0x80 >> _shiftSampled);
        }
        if (++_shiftSampled == _shiftLength && _shiftFromPin && !_xckFree)
        {
            // A slave's frame is out when its last bit is sampled; the next one waits for the next edges
            _txFrameEnd = Landing;
            TxFrameEnd();
        }
    }

    private void StopRxdFrame()
    {
        if (!_rxPinFrame) return;
        _rxPinFrame = false;
        _rxBusyValue = false;
        _cpu.CancelClockEvent(_rxSampleEvent);
    }

    public void Reset()
    {
        _cpu.Mmio.Data[_config.UCSRA] = UCSRA_UDRE;
        _cpu.Mmio.Data[_config.UCSRB] = 0;
        _cpu.Mmio.Data[_config.UCSRC] = UCSRC_UCSZ1 | UCSRC_UCSZ0; // default: 8 bits per byte
        RestartBaudCount();
        _cpu.CancelClockEvent(_txFrameEndEvent);
        _cpu.CancelClockEvent(_txLoadEvent);
        _txLoadPending = false;
        _txCommitted = false;
        ClearXckLine();
        _txShiftBusy = false;
        _txBufferFull = false;
        _shiftLoaded = false;
        FlushReceiver();
        UpdatePins();
        UpdateXck();
        _incomingRxBuffer = 0;
        _incomingFrameError = false;
        _incomingParityError = false;
        _lineBuffer.Clear();
    }

    /// <summary>
    /// Delivers a received frame to the USART: the start bit is detected now, and the frame is
    /// complete now (<paramref name="immediate"/>) or when its first stop bit has been sampled, as on
    /// the pins (USBSn does not count: "The Receiver ignores this setting"), about 9.6 bit times after the
    /// start bit for 8N1; the receiver takes the next frame from then. A synchronous slave, whose bit time
    /// is the external XCK, takes the frame at once. <paramref name="value"/>
    /// holds the data bits, with the ninth in bit 8. <paramref name="frameError"/> models a zero
    /// first stop bit (FE; in multi-processor mode with 5 to 8 data bits, a data frame) and
    /// <paramref name="parityError"/> a parity mismatch (UPE, reported only while UPMn1 enables parity checking). Up to two frames wait in the receive
    /// buffer and a third in the shift register; a further start bit overwrites that third frame,
    /// and DOR is reported with the next frame read. Returns false when the frame cannot be taken:
    /// the receiver is disabled, another frame is still arriving, the USART is in master SPI mode, or its
    /// clock is stopped.
    /// </summary>
    public bool WriteByte(ushort value, bool immediate = false, bool frameError = false, bool parityError = false)
    {
        // Without its clock (a sleep mode below idle, or PRUSARTn) the receiver takes nothing
        if (_rxBusyValue || !RxEnable || MasterSpiMode || !_clock.Running) return false;

        RxStartBit();
        // A synchronous slave's bits come at the rate of the master's XCK, which the host does not give: UBRR plays no
        // part ("Internal clock generation is used for the asynchronous and the synchronous master modes of
        // operation"), so the frame it delivers is taken as clocked in already
        if (immediate || (SyncMode && _xckPort != null && !_xckPort.IsDdrOutput(_config.XckPin)))
        {
            RxFrameEnd(value, frameError, parityError);
        }
        else
        {
            _rxBusyValue = true;
            _incomingRxBuffer = value;
            _incomingFrameError = frameError;
            _incomingParityError = parityError;
            _rxFrameEndEvent = _cpu.ScheduleClockEvent(_rxCompleteAction, RxFrameCycles, _clock);
        }

        return true;
    }

    // From the start bit to the moment the frame is in the receive buffer: "When the first stop bit is received ... the
    // contents of the Shift Register will be moved into the receive buffer" (Receiving Frames with 5 to 8 Data Bits),
    // and USBSn: "The Receiver ignores this setting". The pins give the same moment: the third sample of the first stop
    // bit (samples 8, 9 and 10 of 16, 4, 5 and 6 of 8), or its sampling edge in mid-bit in synchronous mode.
    private int RxFrameCycles
    {
        get
        {
            var stopBit = 1 + BitsPerChar + (ParityEnabled ? 1 : 0);
            var ticks = SyncMode ? 2 * stopBit + 1 : stopBit * Multiplier + Multiplier / 2 + 1;
            return ticks * (UBRR + 1);
        }
    }

    // "A Data OverRun occurs when the receive buffer is full (two characters), it is a new character
    // waiting in the Receive Shift Register, and a new start bit is detected" (datasheet, Receiver Error Flags)
    private void RxStartBit()
    {
        if (_rxCount < 2 || !_rxShiftFull) return;
        _rxShiftFull = false;
        _rxOverrun = true;
    }

    private void RxFrameEnd(ushort value, bool frameError, bool parityError)
    {
        // Multi-processor mode: frames whose type bit (the ninth bit, or else the first stop bit) is zero are ignored (datasheet, Multi-processor Communication Mode)
        var ignored = (_cpu.Mmio.Data[_config.UCSRA] & UCSRA_MPCM) != 0 && !MasterSpiMode &&
                      (BitsPerChar == 9 ? (value & 0x100) == 0 : frameError);
        if (!ignored)
        {
            _rxShiftData = value;
            // "If Parity Check is not enabled the UPEn bit will always be read zero" (Receiver Error Flags): UPMn1 as
            // it is when the frame is received
            _rxShiftStatus = (byte)((frameError ? UCSRA_FE : 0) | (parityError && ParityEnabled ? UCSRA_UPE : 0));
            _rxShiftFull = true;
            RxShiftToBuffer();
            UpdateRxStatus();
        }

        OnRxComplete?.Invoke();
    }

    private void RxShiftToBuffer()
    {
        if (!_rxShiftFull || _rxCount == 2) return;
        var status = (byte)(_rxShiftStatus | (_rxOverrun ? UCSRA_DOR : 0));
        if (_rxCount == 0)
        {
            _rxData0 = _rxShiftData;
            _rxStatus0 = status;
        }
        else
        {
            _rxData1 = _rxShiftData;
            _rxStatus1 = status;
        }

        _rxCount++;
        _rxShiftFull = false;
        _rxOverrun = false;
    }

    // RXC, FE, DOR, UPE and RXB8 show the frame at the head of the buffer (datasheet, Receiving Frames with 9 Data Bits)
    private void UpdateRxStatus()
    {
        var ucsra = _cpu.Mmio.Data[_config.UCSRA] & ~(UCSRA_FE | UCSRA_DOR | UCSRA_UPE);
        var ucsrb = _cpu.Mmio.Data[_config.UCSRB] & ~UCSRB_RXB8;
        // The error flags read zero in master SPI mode (datasheet, USART in SPI Mode)
        if (_rxCount > 0 && !MasterSpiMode)
        {
            ucsra |= _rxStatus0;
            if ((_rxData0 & 0x100) != 0) ucsrb |= UCSRB_RXB8;
        }

        _cpu.Mmio.Data[_config.UCSRA] = (byte)ucsra;
        _cpu.Mmio.Data[_config.UCSRB] = (byte)ucsrb;
        if (_rxCount > 0)
        {
            _cpu.SetInterruptFlag(_rxc);
        }
        else
        {
            _cpu.ClearInterrupt(_rxc);
        }
    }

    private void FlushReceiver()
    {
        StopRxdFrame();
        _cpu.CancelClockEvent(_rxFrameEndEvent);
        _rxBusyValue = false;
        _rxCount = 0;
        _rxShiftFull = false;
        _rxOverrun = false;
        UpdateRxStatus();
    }
}

public class UsartConfig
{
    public byte RxCompleteInterrupt { get; set; }
    public byte DataRegisterEmptyInterrupt { get; set; }
    public byte TxCompleteInterrupt { get; set; }

    public ushort UCSRA { get; set; }
    public ushort UCSRB { get; set; }
    public ushort UCSRC { get; set; }
    public ushort UBRRL { get; set; }
    public ushort UBRRH { get; set; }
    public ushort UDR { get; set; }

    /// <summary>PORTx address of the port that holds RXD, or 0 when the pin is not modelled.</summary>
    public ushort RxdPort { get; set; }
    public byte RxdPin { get; set; }
    /// <summary>PORTx address of the port that holds TXD, or 0 when the pin is not modelled.</summary>
    public ushort TxdPort { get; set; }
    public byte TxdPin { get; set; }
    /// <summary>PORTx address of the port that holds XCK, or 0 when the pin is not modelled.</summary>
    public ushort XckPort { get; set; }
    public byte XckPin { get; set; }
}