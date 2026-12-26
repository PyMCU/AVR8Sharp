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
    private readonly UsartConfig _config;
    private readonly uint _freqHz;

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
    private ClockEventHandle _txFrameEndEvent;
    private bool _txShiftBusy;
    private ulong _txFrameEnd;
    private bool _txBufferFull;
    private ushort _txBuffer; // the byte written to UDR, with TXB8 as it was at the write in bit 8
    private byte _spiRxByte;
    private readonly Action _rxCompleteAction;
    private ushort _incomingRxBuffer;
    private bool _incomingFrameError;
    private bool _incomingParityError;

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
    /// slave sends back. With no callback the line reads high (0xFF).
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
    /// True when the USART is in synchronous master mode (UMSEL1:0 = 01). In this mode
    /// the baud divisor is f/(2·(UBRR+1)) and the U2X bit is ignored.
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
        get { return _freqHz / (Multiplier * (1 + UBRR)); }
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
        _freqHz = freqHz;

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
        
        cpu.Mmio.RegisterWrite(_config.UCSRA, (value, oldValue, _, _) =>
        {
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
                OnConfigurationChange?.Invoke();
            }

            return true;
        });

        cpu.Mmio.RegisterWrite(_config.UCSRB, (value, oldValue, _, _) =>
        {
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

            if ((value & UCSRB_TXEN) != 0 && (oldValue & UCSRB_TXEN) == 0)
            {
                // A byte written while the transmitter was off goes out now (datasheet, UDRn)
                if (_txBufferFull && !_txShiftBusy) StartShift(_cpu.Cycles);
                if (!_txBufferFull) _cpu.SetInterruptFlag(_udre);
            }

            if ((value & UCSRB_CFG_MASK) != (oldValue & UCSRB_CFG_MASK))
            {
                OnConfigurationChange?.Invoke();
            }

            return true;
        });

        cpu.Mmio.RegisterWrite(_config.UCSRC, (value, _, _, _) =>
        {
            _cpu.Mmio.Data[_config.UCSRC] = value;
            UpdateCalculatedValues();
            OnConfigurationChange?.Invoke();
            return true;
        });

        _cpu.Mmio.RegisterRead(_config.UDR, _ =>
        {
            if (_rxCount == 0) return 0;
            var result = _rxData0 & _cachedRxMask & 0xFF;
            _rxData0 = _rxData1;
            _rxStatus0 = _rxStatus1;
            _rxCount--;
            RxShiftToBuffer();
            UpdateRxStatus();
            return (byte)result;
        });

        cpu.Mmio.RegisterWrite(_config.UDR, (value, _, _, _) =>
        {
            _cpu.ClearInterrupt(_txc);
            // Written while UDRE is clear: ignored by the transmitter (19.10.1)
            if (_txBufferFull) return false;
            _txBuffer = (ushort)(value | (_cpu.Mmio.Data[_config.UCSRB] & UCSRB_TXB8) << 8);
            _txBufferFull = true;
            // The transmitter stays on until its frames are out, even with TXEN cleared (datasheet, Disabling the Transmitter);
            // when it is off, the byte waits in the buffer (datasheet, UDRn)
            if (_txShiftBusy || !TxEnable)
            {
                _cpu.ClearInterrupt(_udre);
                return false;
            }

            StartShift(_cpu.Cycles);
            return false;
        });

        cpu.Mmio.RegisterWrite(_config.UBRRH, (value, _, _, _) =>
        {
            _cpu.Mmio.Data[_config.UBRRH] = value;
            UpdateCalculatedValues();
            OnConfigurationChange?.Invoke();
            return true;
        });

        cpu.Mmio.RegisterWrite(_config.UBRRL, (value, _, _, _) =>
        {
            _cpu.Mmio.Data[_config.UBRRL] = value;
            UpdateCalculatedValues();
            OnConfigurationChange?.Invoke();
            return true;
        });
    }
    
    private void TxFrameEnd()
    {
        // Master SPI mode: the byte clocked in from the slave is complete with the byte sent
        if (MasterSpiMode && RxEnable) RxFrameEnd(_spiRxByte, false, false);

        if (!_txBufferFull)
        {
            _txShiftBusy = false;
            _cpu.SetInterruptFlag(_txc);
            return;
        }

        // The next frame starts when this one ended, which may be a few cycles before now
        StartShift(_txFrameEnd);
        _cpu.SetInterruptFlag(_udre);
    }

    private void StartShift(ulong start)
    {
        _txShiftBusy = true;
        _txBufferFull = false;
        _txFrameEnd = start + (ulong)_cachedCyclesPerChar;
        _txFrameEndEvent = _cpu.ScheduleClockEvent(_txCompleteAction, (int)((long)_txFrameEnd - (long)_cpu.Cycles));
        StartFrame(_txBuffer);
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
    }

    public void Reset()
    {
        _cpu.Mmio.Data[_config.UCSRA] = UCSRA_UDRE;
        _cpu.Mmio.Data[_config.UCSRB] = 0;
        _cpu.Mmio.Data[_config.UCSRC] = UCSRC_UCSZ1 | UCSRC_UCSZ0; // default: 8 bits per byte
        _cpu.CancelClockEvent(_txFrameEndEvent);
        _txShiftBusy = false;
        _txBufferFull = false;
        FlushReceiver();
        _incomingRxBuffer = 0;
        _incomingFrameError = false;
        _incomingParityError = false;
        _lineBuffer.Clear();
    }

    /// <summary>
    /// Delivers a received frame to the USART: the start bit is detected now, and the frame is
    /// complete now (<paramref name="immediate"/>) or one frame time later. <paramref name="value"/>
    /// holds the data bits, with the ninth in bit 8. <paramref name="frameError"/> models a zero
    /// first stop bit (FE; in multi-processor mode with 5 to 8 data bits, a data frame) and
    /// <paramref name="parityError"/> a parity mismatch (UPE). Up to two frames wait in the receive
    /// buffer and a third in the shift register; a further start bit overwrites that third frame,
    /// and DOR is reported with the next frame read. Returns false when the frame cannot be taken:
    /// the receiver is disabled, another frame is still arriving, or the USART is in master SPI mode.
    /// </summary>
    public bool WriteByte(ushort value, bool immediate = false, bool frameError = false, bool parityError = false)
    {
        if (_rxBusyValue || !RxEnable || MasterSpiMode) return false;

        RxStartBit();
        if (immediate)
        {
            RxFrameEnd(value, frameError, parityError);
        }
        else
        {
            _rxBusyValue = true;
            _incomingRxBuffer = value;
            _incomingFrameError = frameError;
            _incomingParityError = parityError;
            _rxFrameEndEvent = _cpu.ScheduleClockEvent(_rxCompleteAction, _cachedCyclesPerChar);
        }

        return true;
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
            _rxShiftStatus = (byte)((frameError ? UCSRA_FE : 0) | (parityError ? UCSRA_UPE : 0));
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
}