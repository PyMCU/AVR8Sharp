using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

public class SpiPeripheral
{
	const int SPCR_SPIE = 0x80; // SPI Interrupt Enable
	const int SPCR_SPE = 0x40; // SPI Enable
	const int SPCR_DORD = 0x20; // Data Order (0:MSB first / 1:LSB first)
	const int SPCR_MSTR = 0x10; // Master/Slave select
	const int SPCR_CPOL = 0x08; // Clock Polarity
	const int SPCR_CPHA = 0x04; // Clock Phase
	const int SPCR_SPR1 = 0x02; // SPI Clock Rate Select 1
	const int SPCR_SPR0 = 0x01; // SPI Clock Rate Select 0
	const int SPSR_SPR_MASK = SPCR_SPR1 | SPCR_SPR0; // SPI Clock Rate Select Mask
	
	const int SPSR_SPIF = 0x80; // SPI Interrupt Flag
	const int SPSR_WCOL = 0x40; // Write COLlision Flag
	const int SPSR_SPI2X = 0x01; // Double SPI Speed Bit
	
	const byte BitsPerByte = 8;
	
	public static readonly SpiConfig SpiConfig = new SpiConfig {
		SpiInterrupt = 0x22,
		
		SPCR = 0x4c,
		SPSR = 0x4d,
		SPDR = 0x4e
	};
	
	/// <summary>ATmega2560 SPI: same registers as the ATmega328P; SPI STC is vector 24 -> word 0x30.</summary>
	public static readonly SpiConfig Mega2560SpiConfig = new SpiConfig {
		SpiInterrupt = 0x30,

		SPCR = 0x4c,
		SPSR = 0x4d,
		SPDR = 0x4e
	};

	readonly Cpu _cpu;
	readonly SpiConfig _config;
	readonly uint _freqHz;
	
	bool _transmissionActive = false;
	bool _spsrReadWithSpif = false;
	bool _spsrReadWithWcol = false;
	ClockEventHandle _transferEvent;
	byte _shiftRegister = 0;
	// One completion callback per received byte value (CompleteTransfer only uses the low byte),
	// created on first use: a queued transfer keeps its own value without a closure per byte.
	readonly Action?[] _completeTransferActions = new Action?[256];

	readonly InterruptConfig _spi;

	public Func<byte, int> OnTransfer { get; set; }
	public Action<byte> OnByte { get; set; }
	public Action<byte>? OnSlaveSelect { get; set; }
	public Action<byte>? OnSlaveTransfer { get; set; }
	public bool IsMaster {
		get {
			return (_cpu.Mmio.Data[_config.SPCR] & SPCR_MSTR) != 0;
		}
	}
	public SpiDataOrder DataOrder {
		get {
			return (_cpu.Mmio.Data[_config.SPCR] & SPCR_DORD) != 0 ? SpiDataOrder.LsbFirst : SpiDataOrder.MsbFirst;
		}
	}
	public int SpiMode {
		get {
			var cpha = _cpu.Mmio.Data[_config.SPCR] & SPCR_CPHA;
			var cpol = _cpu.Mmio.Data[_config.SPCR] & SPCR_CPOL;
			return (cpha != 0 ? 2 : 0) | (cpol != 0 ? 1 : 0);
		}
	}
	public int ClockDivider {
		get {
			var baseDivider = (_cpu.Mmio.Data[_config.SPSR] & SPSR_SPI2X) != 0 ? 2 : 4;
			switch (_cpu.Mmio.Data[_config.SPCR] & SPSR_SPR_MASK) {
				case 0b00:
					return baseDivider;
				case 0b01:
					return baseDivider * 4;
				case 0b10:
					return baseDivider * 16;
				case 0b11:
					return baseDivider * 32;
				default:
					return 0;
			}
		}
	}
	public int TransferCycles {
		get {
			return BitsPerByte * ClockDivider;
		}
	}
	public long SpiFrequency {
		get {
			return _freqHz / ClockDivider;
		}
	}

	public SpiPeripheral (Cpu cpu, SpiConfig config, uint freqHz)
	{
		_cpu = cpu;
		_config = config;
		_freqHz = freqHz;
		
		_spi = new InterruptConfig (
			address: _config.SpiInterrupt,
			flagRegister: _config.SPSR,
			flagMask: SPSR_SPIF,
			enableRegister: _config.SPCR,
			enableMask: SPCR_SPIE
		);
		
		OnByte = value => {
			var valueIn = OnTransfer?.Invoke(value) ?? 0;
			_transferEvent = _cpu.ScheduleClockEvent (_completeTransferActions[(byte)valueIn] ??= CaptureTransfer (valueIn), TransferCycles);
		};
		
		OnTransfer = _ => 0;
		
		cpu.Mmio.RegisterWrite(_config.SPDR, (value,_ ,_ ,_ ) => {
			if ((_cpu.Mmio.Data[_config.SPCR] & SPCR_SPE) == 0) {
				// SPI not enabled, ignore write
				return true;
			}

			if (!IsMaster) {
				// A slave only loads its shift register: the byte leaves when an external master clocks it
				// out. SPIF is cleared by the SPSR-then-SPDR sequence alone (datasheet, SPSR), so a reply
				// loaded before the firmware has seen SPIF does not hide the byte that flag announces.
				_shiftRegister = value;
				ClearFlagsSeenInSpsr ();
				return true;
			}
			
			ClearFlagsSeenInSpsr ();
			// Write collision
			if (_transmissionActive) {
				_cpu.Mmio.Data[_config.SPSR] |= SPSR_WCOL;
				return true;
			}
			
			_transmissionActive = true;
			OnByte(value);
			return true;
		});
		
		// SPIF and WCOL are cleared by reading SPSR with the flag set and then accessing SPDR (datasheet SPSR).
		cpu.Mmio.RegisterRead(_config.SPSR, _ => {
			var value = _cpu.Mmio.Data[_config.SPSR];
			_spsrReadWithSpif = (value & SPSR_SPIF) != 0;
			_spsrReadWithWcol = (value & SPSR_WCOL) != 0;
			return value;
		});

		cpu.Mmio.RegisterRead(_config.SPDR, _ => {
			var value = _cpu.Mmio.Data[_config.SPDR];
			ClearFlagsSeenInSpsr ();
			return value;
		});

		cpu.Mmio.RegisterWrite(_config.SPCR, (value, _, _, _) => {
			_cpu.UpdateInterruptEnable (_spi, value);
			// With SPE cleared the SPI is off: the byte being shifted is lost and SPIF is not set
			if (_transmissionActive && (value & SPCR_SPE) == 0) {
				_cpu.CancelClockEvent (_transferEvent);
				_transmissionActive = false;
			}
			return false;
		});

		cpu.Mmio.RegisterWrite(_config.SPSR, (value, _, _, _) =>
		{
			// SPIF and WCOL are read-only; only SPI2X is writable (datasheet SPSR).
			_cpu.Mmio.Data[_config.SPSR] = (byte)((_cpu.Mmio.Data[_config.SPSR] & ~SPSR_SPI2X) | (value & SPSR_SPI2X));
			return true;
		});

		cpu.OnPeripheralReset += () => {
			// Any transfer in flight lost its completion event with the clock events
			_transmissionActive = false;
			_shiftRegister = 0;
			_spsrReadWithSpif = false;
			_spsrReadWithWcol = false;
		};
	}

	void ClearFlagsSeenInSpsr ()
	{
		if (_spsrReadWithWcol) {
			// "The WCOL bit (and the SPIF bit) are cleared" by this sequence (datasheet SPSR)
			_cpu.Mmio.Data[_config.SPSR] &= ~SPSR_WCOL & 0xFF;
			_spsrReadWithSpif = true;
		}
		_spsrReadWithWcol = false;
		if (_spsrReadWithSpif) {
			_spsrReadWithSpif = false;
			_cpu.ClearInterrupt (_spi);
		}
	}

	Action CaptureTransfer (int receivedByte) => () => CompleteTransfer (receivedByte);

	public void CompleteTransfer (int receivedByte)
	{
		// Two-stage model: shift register receives bits during transfer,
		// then the byte is moved to SPDR (the read buffer) on completion.
		_shiftRegister = (byte)receivedByte;
		_cpu.Mmio.Data[_config.SPDR] = _shiftRegister;
		_cpu.SetInterruptFlag (_spi);
		_transmissionActive = false;
	}

	/// <summary>
	/// One byte clocked by an external SPI master while this device is an enabled slave (SPE set, MSTR
	/// clear). The slave shifts out what its shift register holds: the byte the firmware last wrote to
	/// SPDR or, if it wrote none since the previous transfer, the byte received then (the two shift
	/// registers form a ring). The master's byte lands in the receive buffer, where it replaces one the
	/// firmware has not read yet (the SPI is "double buffered in the receive direction" only, ATmega328P
	/// datasheet, SPI overview). SPIF is set, and the SPI interrupt fires if SPIE is set.
	/// The caller models the SS pin: it calls this only while it holds this slave selected.
	/// </summary>
	/// <returns>False, with <paramref name="slaveByte"/> 0xFF, when the device is not an enabled slave.</returns>
	public bool SimulateMasterTransfer (byte masterByte, out byte slaveByte)
	{
		if ((_cpu.Mmio.Data[_config.SPCR] & SPCR_SPE) == 0 || IsMaster) {
			slaveByte = 0xFF;
			return false;
		}

		slaveByte = _shiftRegister;
		_shiftRegister = masterByte;
		_cpu.Mmio.Data[_config.SPDR] = masterByte;
		OnSlaveTransfer?.Invoke (masterByte);
		_cpu.SetInterruptFlag (_spi);
		return true;
	}

	/// <summary>
	/// <see cref="SimulateMasterTransfer"/> for a master that does not look at the reply.
	/// </summary>
	public void SimulateIncomingMasterByte (byte masterByte) => SimulateMasterTransfer (masterByte, out _);
}

public class SpiConfig
{
	public byte SpiInterrupt { get; set; }
	
	public byte SPCR { get; set; }
	public byte SPSR { get; set; }
	public byte SPDR { get; set; }
}

public enum SpiDataOrder
{
	MsbFirst,
	LsbFirst
}
