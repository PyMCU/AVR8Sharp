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
		SPDR = 0x4e,

		Port = 0x25, // PORTB
		SsPin = 2,
		MosiPin = 3,
		MisoPin = 4,
		SckPin = 5
	};
	
	/// <summary>ATmega2560 SPI: same registers as the ATmega328P; SPI STC is vector 24 -> word 0x30.</summary>
	public static readonly SpiConfig Mega2560SpiConfig = new SpiConfig {
		SpiInterrupt = 0x30,

		SPCR = 0x4c,
		SPSR = 0x4d,
		SPDR = 0x4e,

		Port = 0x25, // PORTB
		SsPin = 0,
		SckPin = 1,
		MosiPin = 2,
		MisoPin = 3
	};

	readonly Cpu _cpu;
	// Transfers take their time on this clock, which the sleep modes that stop clkI/O hold
	readonly ClockGate _clock;

	/// <summary>The SPI's clock, for the power reduction register (PRSPI).</summary>
	public ClockGate ClockGate => _clock;
	readonly SpiConfig _config;
	/// <summary>
	/// The CPU frequency <see cref="SpiFrequency"/> is computed from: the constructor's value, which a board
	/// updates when CLKPR changes the clock. The bit timing is in cycles and does not depend on it.
	/// </summary>
	public uint FrequencyHz { get; set; }
	
	bool _transmissionActive = false;
	bool _spsrReadWithSpif = false;
	bool _spsrReadWithWcol = false;
	ClockEventHandle _transferEvent;
	byte _shiftRegister = 0;
	// One completion callback per received byte value (CompleteTransfer only uses the low byte),
	// created on first use: a queued transfer keeps its own value without a closure per byte.
	readonly Action?[] _completeTransferActions = new Action?[256];

	readonly InterruptConfig _spi;

	readonly Func<byte, int> _noDevice = _ => 0;
	GpioPort? _port;
	readonly Action _masterEdgeAction;
	readonly Action<bool> _ssEdgeAction;
	readonly Action<bool> _sckEdgeAction;
	ulong _transferStart;
	int _halfPeriod;
	int _edge;
	byte _masterOut;
	int _masterIn;
	bool _sampleMiso;
	int _slaveBits;
	int _slaveIn;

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
			// Mode 1 is CPOL = 0, CPHA = 1 and mode 2 is CPOL = 1, CPHA = 0 (datasheet, CPOL and CPHA Functionality)
			var cpha = _cpu.Mmio.Data[_config.SPCR] & SPCR_CPHA;
			var cpol = _cpu.Mmio.Data[_config.SPCR] & SPCR_CPOL;
			return (cpol != 0 ? 2 : 0) | (cpha != 0 ? 1 : 0);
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
			return FrequencyHz / ClockDivider;
		}
	}

	public SpiPeripheral (Cpu cpu, SpiConfig config, uint freqHz)
	{
		_cpu = cpu;
		_config = config;
		FrequencyHz = freqHz;
		_clock = cpu.CreateClockGate (ClockKind.Io);
		
		_spi = new InterruptConfig (
			address: _config.SpiInterrupt,
			flagRegister: _config.SPSR,
			flagMask: SPSR_SPIF,
			enableRegister: _config.SPCR,
			enableMask: SPCR_SPIE
		);
		
		OnByte = value => {
			var device = OnTransfer != null && OnTransfer != _noDevice;
			// Bit by bit only when it can be seen: a listener on the port, or MISO to sample
			if (_port != null && (!device || _port.HasListeners)) {
				StartMasterPins (value, device);
				return;
			}
			var valueIn = OnTransfer?.Invoke(value) ?? 0;
			_transferEvent = _cpu.ScheduleClockEvent (_completeTransferActions[(byte)valueIn] ??= CaptureTransfer (valueIn), (int)(Landing + (ulong)TransferCycles - _clock.Cycles), _clock);
		};
		
		OnTransfer = _noDevice;
		_masterEdgeAction = MasterEdge;
		_ssEdgeAction = SsEdge;
		_ssCheckAction = () => SsLevel (_port!.ReadPin (_config.SsPin));
		_masterSsCheckAction = MasterSsCheck;
		_sckEdgeAction = SckEdge;
		
		// "The current state of the peripheral is frozen and the I/O registers can not be read or written" (Power
		// Reduction Register): with PRSPI set a write changes nothing and a read is no step of the SPSR-SPDR sequence
		cpu.Mmio.RegisterWrite(_config.SPDR, (value,_ ,_ ,_ ) => {
			if (_clock.PowerReduced) return true;
			if ((_cpu.Mmio.Data[_config.SPCR] & SPCR_SPE) == 0) {
				// SPI not enabled, ignore write
				return true;
			}

			if (!IsMaster) {
				// A slave only loads its shift register: the byte leaves when an external master clocks it
				// out. SPIF is cleared by the SPSR-then-SPDR sequence alone (datasheet, SPSR), so a reply
				// loaded before the firmware has seen SPIF does not hide the byte that flag announces.
				ClearFlagsSeenInSpsr ();
				// "The WCOL bit is set if the SPI Data Register (SPDR) is written during a data transfer" (SPSR);
				// the transmit side is not buffered, so the byte being shifted out stays as it is.
				if (_slaveBits != 0) {
					_cpu.Mmio.Data[_config.SPSR] |= SPSR_WCOL;
					return true;
				}
				_shiftRegister = value;
				if (SlaveSelected) SlaveOutput ();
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
			if (_clock.PowerReduced) return value;
			_spsrReadWithSpif = (value & SPSR_SPIF) != 0;
			_spsrReadWithWcol = (value & SPSR_WCOL) != 0;
			return value;
		});

		cpu.Mmio.RegisterRead(_config.SPDR, _ => {
			var value = _cpu.Mmio.Data[_config.SPDR];
			if (!_clock.PowerReduced) ClearFlagsSeenInSpsr ();
			return value;
		});

		cpu.Mmio.RegisterWrite(_config.SPCR, (value, _, _, _) => {
			if (_clock.PowerReduced) return true;
			_cpu.Mmio.Data[_config.SPCR] = value;
			_cpu.UpdateInterruptEnable (_spi, value);
			// With SPE cleared the SPI is off: the byte being shifted is lost and SPIF is not set
			if (_transmissionActive && (value & SPCR_SPE) == 0) {
				_cpu.CancelClockEvent (_transferEvent);
				_transmissionActive = false;
			}
			// No longer an enabled slave: a partly shifted byte is dropped, so it cannot block SPDR writes later
			if ((value & (SPCR_SPE | SPCR_MSTR)) != SPCR_SPE) {
				_slaveBits = 0;
				_slaveIn = 0;
			}
			UpdatePins ();
			return true;
		});

		cpu.Mmio.RegisterWrite(_config.SPSR, (value, _, _, _) =>
		{
			if (_clock.PowerReduced) return true;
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
			_slaveBits = 0;
			_slaveIn = 0;
			UpdatePins ();
		};
	}

	bool SlaveSelected => _port != null && (_cpu.Mmio.Data[_config.SPCR] & (SPCR_SPE | SPCR_MSTR)) == SPCR_SPE && !_port.ReadPin (_config.SsPin);

	int BitMask (int bit) => (_cpu.Mmio.Data[_config.SPCR] & SPCR_DORD) != 0 ? 1 << bit : 0x80 >> bit;

	// The port overrides of SPI Pin Overrides (datasheet, Table 18-1) and Alternate Functions of Port B
	void UpdatePins ()
	{
		if (_config.Port == 0) return;
		if (_port == null) {
			_port = _cpu.GpioByPort.GetValueOrDefault (_config.Port);
			if (_port == null) return;
			_port.AddPeripheralInput (_config.SsPin, _ssEdgeAction);
			_port.AddPeripheralInput (_config.SckPin, _sckEdgeAction);
			// SS is a level for a master: "If the SS pin is driven low by peripheral circuitry when the SPI is configured
			// as a Master with the SS pin defined as an input" (Master Mode). It becomes so without an edge when the outside
			// starts driving an SS that already reads low, or when DDRx makes an SS driven low from outside an input.
			_port.AddOutsideDriveListener (_config.SsPin, _masterSsCheckAction);
			// DDRx is the address below PORTx on these chips; the port's own hook has stored the value by now
			_cpu.Mmio.RegisterWrite ((ushort)(_config.Port - 1), (value, oldValue, _, mask) => {
				if (((value ^ oldValue) & mask & (1 << _config.SsPin)) != 0) MasterSsCheck ();
				return false;
			});
		}
		var ss = (byte)(1 << _config.SsPin);
		var sck = (byte)(1 << _config.SckPin);
		var mosi = (byte)(1 << _config.MosiPin);
		var miso = (byte)(1 << _config.MisoPin);
		var all = (byte)(ss | sck | mosi | miso);
		var spcr = _cpu.Mmio.Data[_config.SPCR];
		if ((spcr & SPCR_SPE) == 0) {
			_port.OverridePins (all, 0, 0, 0);
		} else if ((spcr & SPCR_MSTR) != 0) {
			if (!_transmissionActive) _port.SetAlternateValue (_config.SckPin, (spcr & SPCR_CPOL) != 0);
			_port.OverridePins (all, miso, 0, (byte)(sck | mosi));
			// A master whose SS is an input held low by another device turns slave (datasheet, SS Pin Functionality)
			if (!_port.IsDdrOutput (_config.SsPin) && _port.IsDrivenLow (_config.SsPin)) ModeFault ();
		} else {
			var selected = !_port.ReadPin (_config.SsPin);
			if (selected) SlaveOutput ();
			_port.OverridePins (all, (byte)(ss | sck | mosi | (selected ? 0 : miso)), 0, selected ? miso : (byte)0);
		}
	}

	// A master whose SS is an input driven low from outside turns slave. A floating input that merely reads 0 is driven
	// by nothing: no fault until something drives it low.
	void MasterSsCheck ()
	{
		if ((_cpu.Mmio.Data[_config.SPCR] & (SPCR_SPE | SPCR_MSTR)) != (SPCR_SPE | SPCR_MSTR)) return;
		if (!_clock.Running) {
			if (!_cpu.IsClockEventPending (_ssCheckEvent)) _ssCheckEvent = _cpu.ScheduleClockEvent (_ssCheckAction, 0, _clock);
			return;
		}
		if (!_port!.IsDdrOutput (_config.SsPin) && _port.IsDrivenLow (_config.SsPin)) ModeFault ();
	}

	readonly Action _masterSsCheckAction;

	void ModeFault ()
	{
		_cpu.Mmio.Data[_config.SPCR] &= unchecked((byte)~SPCR_MSTR);
		_cpu.CancelClockEvent (_transferEvent);
		_transmissionActive = false;
		_cpu.SetInterruptFlag (_spi);
		UpdatePins ();
	}

	// "The current state of the peripheral is frozen" (Power Reduction Register), and the logic that reacts to SS runs
	// on the SPI's clock: with PRSPI set, or in a sleep that stops clkI/O, SS is looked at again when the clock runs.
	// SS is a level ("it must be held high to ensure Master SPI operation", Master Mode; "When SS is held low, the SPI
	// is activated", Slave Mode), so a master that finds it low then has its mode fault then.
	void SsEdge (bool level)
	{
		if (!_clock.Running) {
			if (!_cpu.IsClockEventPending (_ssCheckEvent)) _ssCheckEvent = _cpu.ScheduleClockEvent (_ssCheckAction, 0, _clock);
			return;
		}
		SsLevel (level);
	}

	ClockEventHandle _ssCheckEvent;
	readonly Action _ssCheckAction;

	void SsLevel (bool level)
	{
		var spcr = _cpu.Mmio.Data[_config.SPCR];
		if ((spcr & SPCR_SPE) == 0) return;
		if ((spcr & SPCR_MSTR) != 0) {
			if (!level && !_port!.IsDdrOutput (_config.SsPin) && _port.IsDrivenLow (_config.SsPin)) ModeFault ();
			return;
		}
		// A high SS resets the slave logic, drops a partial byte and releases MISO (datasheet, SS Pin Functionality)
		_slaveBits = 0;
		_slaveIn = 0;
		UpdatePins ();
		OnSlaveSelect?.Invoke (level ? (byte)1 : (byte)0);
	}

	void SckEdge (bool level)
	{
		if (!SlaveSelected || !_clock.Running) return;
		var spcr = _cpu.Mmio.Data[_config.SPCR];
		var leading = level != ((spcr & SPCR_CPOL) != 0);
		// CPHA = 0 samples on the leading edge and sets up on the trailing one, CPHA = 1 the other way round (datasheet, Table 18-2)
		if (leading == ((spcr & SPCR_CPHA) == 0)) {
			if (_port!.ReadPin (_config.MosiPin)) _slaveIn |= BitMask (_slaveBits);
			if (++_slaveBits < BitsPerByte) return;
			_slaveBits = 0;
			_shiftRegister = (byte)_slaveIn;
			_cpu.Mmio.Data[_config.SPDR] = _shiftRegister;
			_slaveIn = 0;
			OnSlaveTransfer?.Invoke (_shiftRegister);
			_cpu.SetInterruptFlag (_spi);
		} else {
			SlaveOutput ();
		}
	}

	void SlaveOutput ()
	{
		_port!.SetAlternateValue (_config.MisoPin, (_shiftRegister & BitMask (_slaveBits)) != 0);
	}

	void StartMasterPins (byte value, bool device)
	{
		_masterOut = value;
		_sampleMiso = !device;
		_masterIn = device ? OnTransfer!.Invoke (value) & 0xff : 0;
		_transferStart = Landing;
		_halfPeriod = ClockDivider / 2;
		_edge = 0;
		if ((_cpu.Mmio.Data[_config.SPCR] & SPCR_CPHA) == 0) {
			_port!.SetAlternateValue (_config.MosiPin, (value & BitMask (0)) != 0);
			_transferEvent = _cpu.ScheduleClockEvent (_masterEdgeAction, (int)(_transferStart + (ulong)_halfPeriod - _clock.Cycles), _clock);
		} else {
			MasterEdge ();
		}
	}

	// Edge 2n is the leading edge of bit n; the byte is complete after the 16th edge, eight SCK periods after the SPDR write
	void MasterEdge ()
	{
		// One edge an event, each on its own cycle (see At)
		if (_edge == 2 * BitsPerByte) {
			CompleteTransfer (_masterIn);
			return;
		}
		var spcr = _cpu.Mmio.Data[_config.SPCR];
		var cpha = (spcr & SPCR_CPHA) != 0;
		var leading = (_edge & 1) == 0;
		var bit = _edge >> 1;
		_port!.SetAlternateValue (_config.SckPin, leading != ((spcr & SPCR_CPOL) != 0));
		if (leading != cpha) {
			if (_sampleMiso && _port.ReadPin (_config.MisoPin)) _masterIn |= BitMask (bit);
		} else {
			var next = cpha ? bit : bit + 1;
			if (next < BitsPerByte) _port.SetAlternateValue (_config.MosiPin, (_masterOut & BitMask (next)) != 0);
		}
		_edge++;
		var offset = _edge == 2 * BitsPerByte || cpha ? _edge * _halfPeriod : (_edge + 1) * _halfPeriod;
		_transferEvent = At (_masterEdgeAction, _transferStart + (ulong)offset);
	}

	// A clock event on the cycle of the SPI's clock it is due on. A callback served after the instruction that was running
	// when it fell due may find that cycle passed for the next event it schedules: that one is then served with the others
	// due, at once, with Cpu.EventCycle its own cycle, so what the SPI does does not follow the instructions.
	ClockEventHandle At (Action action, ulong due)
	{
		var now = _clock.Cycles;
		if (due > now || !_clock.Running) return _cpu.ScheduleClockEvent (action, due > now ? (int)(due - now) : 1, _clock);
		return _cpu.ScheduleClockEventAt (action, _cpu.Cycles - (now - due));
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

	// A transfer starts where the SPDR write lands (Cpu.EventCycle, the end of an instruction's write cycle) and SPIF comes
	// eight SCK periods later. The datasheet gives no count from the write; measured on an ATmega328P at fosc/2, a byte
	// written 16 cycles after the previous one is lost and one written 17 cycles after it goes out (J. Levine, "SPI with
	// a Blindfold On", 2015, oscilloscope captures), which is what this origin gives: a write in cycle C lands at C + 1,
	// SPIF is due on C + 17, and a write in C + 16 still finds the transfer running (WCOL).
	ulong Landing => (ulong)((long)_clock.Cycles + ((long)_cpu.EventCycle - (long)_cpu.Cycles));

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
	/// The slave's "control logic will sample the incoming signal of the SCK pin", which needs its clock: with clkI/O
	/// stopped by a sleep mode deeper than idle, or by PRSPI, the byte is not taken, as on the pins.
	/// </summary>
	/// <returns>False, with <paramref name="slaveByte"/> 0xFF and nothing changed, when the device is not an enabled slave
	/// or its clock is stopped (a sleep mode that stops clkI/O, or PRSPI).</returns>
	public bool SimulateMasterTransfer (byte masterByte, out byte slaveByte)
	{
		if ((_cpu.Mmio.Data[_config.SPCR] & SPCR_SPE) == 0 || IsMaster || !_clock.Running) {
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

	/// <summary>PORTx address of the port that holds SS, SCK, MOSI and MISO, or 0 when the pins are not modelled.</summary>
	public ushort Port { get; set; }
	public byte SsPin { get; set; }
	public byte SckPin { get; set; }
	public byte MosiPin { get; set; }
	public byte MisoPin { get; set; }
}

public enum SpiDataOrder
{
	MsbFirst,
	LsbFirst
}
