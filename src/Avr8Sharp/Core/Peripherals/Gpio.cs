using System.Runtime.CompilerServices;
using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

public class GpioPort
{
	public static readonly ExternalInterrupt INT0 = new ExternalInterrupt (
		eicr: 0x69,
		eimsk: 0x3d,
		eifr: 0x3c,
		iscOffset: 0,
		index: 0,
		interrupt: 2
	);
	
	public static readonly ExternalInterrupt INT1 = new ExternalInterrupt (
		eicr: 0x69,
		eimsk: 0x3d,
		eifr: 0x3c,
		iscOffset: 2,
		index: 1,
		interrupt: 4
	);
	
	public static readonly PinChangeInterrupt PCINT0 = new PinChangeInterrupt (
		pcie: 0,
		pcicr: 0x68,
		pcifr: 0x3b,
		pcmsk: 0x6b,
		pinChangeInterrupt: 6,
		mask: 0xFF,
		offset: 0
	);

	public static readonly PinChangeInterrupt PCINT1 = new PinChangeInterrupt (
		pcie:1,
		pcicr:0x68,
		pcifr:0x3b,
		pcmsk:0x6c,
		pinChangeInterrupt:8,
		mask:0xFF,
		offset:0
	);
	
	public static readonly PinChangeInterrupt PCINT2 = new PinChangeInterrupt (
		pcie: 2,
		pcicr: 0x68,
		pcifr: 0x3b,
		pcmsk: 0x6d,
		pinChangeInterrupt: 10,
		mask: 0xFF,
		offset: 0
	);
	
	public static readonly GpioPortConfig PortAConfig = new GpioPortConfig (
		pin: 0x20,
		ddr: 0x21,
		port: 0x22,
		externalInterrupts: []
	);
	
	public static readonly GpioPortConfig PortBConfig = new GpioPortConfig (
		pin: 0x23,
		ddr: 0x24,
		port: 0x25,
		
		// Interrupt settings
		pinChange: PCINT0,
		externalInterrupts: []
	);
	
	public static readonly GpioPortConfig PortCConfig = new GpioPortConfig (
		pin: 0x26,
		ddr: 0x27,
		port: 0x28,
		
		// Interrupt settings
		pinChange: PCINT1,
		externalInterrupts: [],
		// DIDR0 ADC5D..ADC0D
		digitalInputDisable: 0x7e, digitalInputDisableMask: 0x3f
	);
	
	public static readonly GpioPortConfig PortDConfig = new GpioPortConfig (
		pin: 0x29,
		ddr: 0x2a,
		port: 0x2b,
		
		// Interrupt settings
		pinChange: PCINT2,
		externalInterrupts: [null, null, INT0, INT1, ],
		// DIDR1 AIN0D, AIN1D: PD6, PD7
		digitalInputDisable: 0x7f, digitalInputDisableMask: 0x03, digitalInputDisableShift: 6
	);

	public static readonly GpioPortConfig PortEConfig = new GpioPortConfig (
		pin: 0x2c,
		ddr: 0x2d,
		port: 0x2e,
		externalInterrupts: []
	);
	
	public static readonly GpioPortConfig PortFConfig = new GpioPortConfig (
		pin: 0x2f,
		ddr: 0x30,
		port: 0x31,
		externalInterrupts: []
	);
	
	public static readonly GpioPortConfig PortGConfig = new GpioPortConfig (
		pin: 0x32,
		ddr: 0x33,
		port: 0x34,
		externalInterrupts: []
	);
	
	public static readonly GpioPortConfig PortHConfig = new GpioPortConfig (
		pin: 0x100,
		ddr: 0x101,
		port: 0x102,
		externalInterrupts: []
	);
	
	public static readonly GpioPortConfig PortJConfig = new GpioPortConfig (
		pin: 0x103,
		ddr: 0x104,
		port: 0x105,
		externalInterrupts: []
	);
	
	public static readonly GpioPortConfig PortKConfig = new GpioPortConfig (
		pin: 0x106,
		ddr: 0x107,
		port: 0x108,
		externalInterrupts: []
	);
	
	public static readonly GpioPortConfig PortLConfig = new GpioPortConfig (
		pin: 0x109,
		ddr: 0x10a,
		port: 0x10b,
		externalInterrupts: []
	);
	
	// ── ATmega2560 ──────────────────────────────────────────────────────────
	// Naming scheme for every Mega peripheral config in the core: Mega2560<Peripheral>Config
	// (Mega2560Timer3Config, Mega2560Usart1Config, Mega2560PortBConfig ...). Interrupt "address"
	// values are word indices = avr-libc vector number x 2 (the ATmega2560 uses 4-byte JMP vectors).
	// Checked against the ATmega2560 datasheet register summary and interrupt vector table.

	/// <summary>ATmega2560 INT0 (PD0): EICRA ISC00/01, vector 1 -> word 0x02.</summary>
	public static readonly ExternalInterrupt Mega2560INT0 = new ExternalInterrupt (eicr: 0x69, eimsk: 0x3d, eifr: 0x3c, iscOffset: 0, index: 0, interrupt: 0x02);
	/// <summary>ATmega2560 INT1 (PD1): EICRA ISC10/11, vector 2 -> word 0x04.</summary>
	public static readonly ExternalInterrupt Mega2560INT1 = new ExternalInterrupt (eicr: 0x69, eimsk: 0x3d, eifr: 0x3c, iscOffset: 2, index: 1, interrupt: 0x04);
	/// <summary>ATmega2560 INT2 (PD2): EICRA ISC20/21, vector 3 -> word 0x06.</summary>
	public static readonly ExternalInterrupt Mega2560INT2 = new ExternalInterrupt (eicr: 0x69, eimsk: 0x3d, eifr: 0x3c, iscOffset: 4, index: 2, interrupt: 0x06);
	/// <summary>ATmega2560 INT3 (PD3): EICRA ISC30/31, vector 4 -> word 0x08.</summary>
	public static readonly ExternalInterrupt Mega2560INT3 = new ExternalInterrupt (eicr: 0x69, eimsk: 0x3d, eifr: 0x3c, iscOffset: 6, index: 3, interrupt: 0x08);
	/// <summary>ATmega2560 INT4 (PE4): EICRB ISC40/41, vector 5 -> word 0x0A.</summary>
	public static readonly ExternalInterrupt Mega2560INT4 = new ExternalInterrupt (eicr: 0x6a, eimsk: 0x3d, eifr: 0x3c, iscOffset: 0, index: 4, interrupt: 0x0a, edgeNeedsIoClock: true);
	/// <summary>ATmega2560 INT5 (PE5): EICRB ISC50/51, vector 6 -> word 0x0C.</summary>
	public static readonly ExternalInterrupt Mega2560INT5 = new ExternalInterrupt (eicr: 0x6a, eimsk: 0x3d, eifr: 0x3c, iscOffset: 2, index: 5, interrupt: 0x0c, edgeNeedsIoClock: true);
	/// <summary>ATmega2560 INT6 (PE6): EICRB ISC60/61, vector 7 -> word 0x0E.</summary>
	public static readonly ExternalInterrupt Mega2560INT6 = new ExternalInterrupt (eicr: 0x6a, eimsk: 0x3d, eifr: 0x3c, iscOffset: 4, index: 6, interrupt: 0x0e, edgeNeedsIoClock: true);
	/// <summary>ATmega2560 INT7 (PE7): EICRB ISC70/71, vector 8 -> word 0x10.</summary>
	public static readonly ExternalInterrupt Mega2560INT7 = new ExternalInterrupt (eicr: 0x6a, eimsk: 0x3d, eifr: 0x3c, iscOffset: 6, index: 7, interrupt: 0x10, edgeNeedsIoClock: true);

	/// <summary>PCINT0 group: PORTB (PCINT0-7), PCMSK0 0x6B, vector 9 -> word 0x12.</summary>
	public static readonly PinChangeInterrupt Mega2560PCINT0 = new PinChangeInterrupt (pcie: 0, pcicr: 0x68, pcifr: 0x3b, pcmsk: 0x6b, pinChangeInterrupt: 0x12, mask: 0xFF, offset: 0);
	/// <summary>PCINT1 group, PE0 half (PCINT8 = PCMSK1 bit 0), vector 10 -> word 0x14.</summary>
	public static readonly PinChangeInterrupt Mega2560PCINT1E = new PinChangeInterrupt (pcie: 1, pcicr: 0x68, pcifr: 0x3b, pcmsk: 0x6c, pinChangeInterrupt: 0x14, mask: 0x01, offset: 0);
	/// <summary>PCINT1 group, PJ0-6 half (PCINT9-15 = PCMSK1 bits 1-7), vector 10 -> word 0x14.</summary>
	public static readonly PinChangeInterrupt Mega2560PCINT1J = new PinChangeInterrupt (pcie: 1, pcicr: 0x68, pcifr: 0x3b, pcmsk: 0x6c, pinChangeInterrupt: 0x14, mask: 0x7F, offset: 1);
	/// <summary>PCINT2 group: PORTK (PCINT16-23), PCMSK2 0x6D, vector 11 -> word 0x16.</summary>
	public static readonly PinChangeInterrupt Mega2560PCINT2 = new PinChangeInterrupt (pcie: 2, pcicr: 0x68, pcifr: 0x3b, pcmsk: 0x6d, pinChangeInterrupt: 0x16, mask: 0xFF, offset: 0);

	/// <summary>ATmega2560 Port A (digital 22-29).</summary>
	public static readonly GpioPortConfig Mega2560PortAConfig = new GpioPortConfig (
		pin: 0x20, ddr: 0x21, port: 0x22,
		externalInterrupts: []
	);

	/// <summary>ATmega2560 Port B (PCINT0-7, OC0A/OC1C/OC1A/OC1B/OC2A, SPI).</summary>
	public static readonly GpioPortConfig Mega2560PortBConfig = new GpioPortConfig (
		pin: 0x23, ddr: 0x24, port: 0x25,
		pinChange: Mega2560PCINT0
	);

	/// <summary>ATmega2560 Port C (digital 30-37).</summary>
	public static readonly GpioPortConfig Mega2560PortCConfig = new GpioPortConfig (
		pin: 0x26, ddr: 0x27, port: 0x28,
		externalInterrupts: []
	);

	/// <summary>ATmega2560 Port D (INT0-3, T0/T1, ICP1).</summary>
	public static readonly GpioPortConfig Mega2560PortDConfig = new GpioPortConfig (
		pin: 0x29, ddr: 0x2a, port: 0x2b,
		externalInterrupts: [Mega2560INT0, Mega2560INT1, Mega2560INT2, Mega2560INT3]
	);

	/// <summary>ATmega2560 Port E (INT4-7, PCINT8, OC3A/B/C, T3, ICP3).</summary>
	public static readonly GpioPortConfig Mega2560PortEConfig = new GpioPortConfig (
		pin: 0x2c, ddr: 0x2d, port: 0x2e,
		pinChange: Mega2560PCINT1E,
		externalInterrupts: [null, null, null, null, Mega2560INT4, Mega2560INT5, Mega2560INT6, Mega2560INT7],
		// DIDR1 AIN0D, AIN1D: PE2, PE3
		digitalInputDisable: 0x7f, digitalInputDisableMask: 0x03, digitalInputDisableShift: 2
	);

	/// <summary>ATmega2560 Port F (ADC0-7).</summary>
	public static readonly GpioPortConfig Mega2560PortFConfig = new GpioPortConfig (
		pin: 0x2f, ddr: 0x30, port: 0x31,
		externalInterrupts: [],
		digitalInputDisable: 0x7e, digitalInputDisableMask: 0xff
	);

	/// <summary>ATmega2560 Port G (OC0B).</summary>
	public static readonly GpioPortConfig Mega2560PortGConfig = new GpioPortConfig (
		pin: 0x32, ddr: 0x33, port: 0x34,
		externalInterrupts: []
	);

	/// <summary>ATmega2560 Port H (OC4A/B/C, OC2B, T4).</summary>
	public static readonly GpioPortConfig Mega2560PortHConfig = new GpioPortConfig (
		pin: 0x100, ddr: 0x101, port: 0x102,
		externalInterrupts: []
	);

	/// <summary>ATmega2560 Port J (PCINT9-15).</summary>
	public static readonly GpioPortConfig Mega2560PortJConfig = new GpioPortConfig (
		pin: 0x103, ddr: 0x104, port: 0x105,
		pinChange: Mega2560PCINT1J
	);

	/// <summary>ATmega2560 Port K (ADC8-15, PCINT16-23).</summary>
	public static readonly GpioPortConfig Mega2560PortKConfig = new GpioPortConfig (
		pin: 0x106, ddr: 0x107, port: 0x108,
		pinChange: Mega2560PCINT2,
		digitalInputDisable: 0x7d, digitalInputDisableMask: 0xff
	);

	/// <summary>ATmega2560 Port L (OC5A/B/C, T5, ICP4/5).</summary>
	public static readonly GpioPortConfig Mega2560PortLConfig = new GpioPortConfig (
		pin: 0x109, ddr: 0x10a, port: 0x10b,
		externalInterrupts: []
	);

	private readonly List<InterruptConfig?> _externalInts = [];
	public event Action<byte, byte>? OnGpioChange;
	private readonly InterruptConfig? _pcint;
	private readonly Cpu _cpu;
	private readonly GpioPortConfig _portConfig;
	private int _pinValue;
	private int _driven;
	// The value overrides (PVOE/PVOV), one per source, each pin = (PORTxn & mask) | value:
	// the timers of TimerPeripheral (with the Output Compare Modulator of PB7)
	private byte _overrideMask = 0xff;
	private byte _overrideValue = 0;
	// the second timer of a pin, the ATtiny85's Timer/Counter1: enabled pins and their levels
	private byte _timer2Enabled;
	private byte _timer2Value;
	// What DriveOutputs applies, worked out when a source changes: output = (PORTx & _pass) | _forced
	private byte _pass = 0xff;
	private byte _forced;
	// Pins where the alternate function wins over the timers instead of being ORed with them
	private readonly byte _alternateWins;
	private byte _lastValue = 0;
	private byte _lastDdr = 0;
	private byte _lastPin = 0;
	private readonly Action<bool>?[] _inputListeners = new Action<bool>?[8];
	// The pins PINx shows: those the chip has and the fuses leave to the port
	private byte _pinMask = 0xff;
	// Pins the fuses take from the port without clearing DDRxn and PORTxn (an ATtiny's RESET and clock pins):
	// not driven, and PINxn reads 0. And the pin of the clock output, an output the port does not drive.
	private byte _disconnected;
	// Pins the fuses or a register take the driver of while their digital input stays on (an external clock input)
	private byte _undriven;
	// Clock inputs whose row keeps the digital input on in every sleep mode but power-down, whatever the other terms say,
	// and off in power-down even against them (ATtiny24/44/84 PB0 with an external clock)
	private byte _clockInput;
	private byte _takenNoPullUp;
	private byte _clockOut;
	// Pull-up overrides of the pins the fuses take (PUOE): kept where the override is off, forced on where PUOV is 1
	private byte _pullUpKeep = 0xff;
	private byte _pullUpForce;
	private readonly int _didrMask;
	// PUD of MCUCR for this port, and the PORTx address, read on every pin update
	private readonly int _pullUpDisable;
	private readonly ushort _portAddress;
	// The addresses of DDRx and PINx, here and not behind _portConfig: every pin write uses them
	private readonly ushort _ddrAddress;
	private readonly ushort _pinAddress;

	// MCUCR, home of PUD, is at this data address on every supported chip
	private const ushort Mcucr = 0x55;

	// Alternate functions of the USART and the SPI: DDOE/DDOV and PVOE/PVOV of the port override tables
	private byte _altDdrMask;
	private byte _altDdrValue;
	private byte _altValueMask;
	private byte _altValue;

	private byte _openCollector;

	/// <summary>Output pins with an open-drain driver: a high output releases the line, and the pin reads what the bus holds.</summary>
	public byte OpenCollector {
		get => _openCollector;
		set {
			_openCollector = value;
			_openDrain = (byte)(value | _usiOpenDrain);
			UpdatePinRegister (_cpu.Mmio.Data[_portConfig.DDR], NextCycle);
		}
	}

	// The USI's SDA and SCL in two-wire mode: open drain too, and their alternate value is the USI's own pull (0 pulls
	// low), which decides with PORTxn whether the pin is driven, "(SDA low + PORTxn low) • DDxn" (DDOV), while the timers'
	// outputs give the level it is driven to (PVOV), so that a high one releases the line
	private byte _usiOpenDrain;
	// Every open-drain pin, the host's and the USI's, as UpdatePins and GetPinState read them
	private byte _openDrain;

	/// <summary>
	/// Hands <paramref name="pins"/> to the USI, or back, in one change of the port: the value override (PVOE) of the pins in
	/// <paramref name="value"/>, the open-drain pull of those in <paramref name="openDrain"/> and the disabled pull-up of those
	/// in <paramref name="noPullUp"/>, so that a change of the wire mode drives the outputs once and makes no edge between.
	/// </summary>
	internal void SetUsiPins (byte pins, byte value, byte openDrain, byte noPullUp)
	{
		_altValueMask = (byte)((_altValueMask & ~pins) | (value & pins));
		_usiOpenDrain = (byte)((_usiOpenDrain & ~pins) | (openDrain & pins));
		_openDrain = (byte)(_openCollector | _usiOpenDrain);
		_usiNoPullUp = (byte)((_usiNoPullUp & ~pins) | (noPullUp & pins));
		_pullUpMask = ~(_usiNoPullUp | _adcNoPullUp | _takenNoPullUp) & 0xff;
		CombineOverrides ();
		var ddr = _cpu.Mmio.Data[_portConfig.DDR];
		WriteGpio (_cpu.Mmio.Data[_portConfig.PORT], ddr);
		UpdatePinRegister (ddr, NextCycle);
	}

	/// <summary>
	/// Works out from the sources what DriveOutputs applies. The timers' outputs OR together, and with the alternate
	/// function (ATmega328P PB3: "PVOV = SPI MSTR OUTPUT + OC2A"; ATtiny85 PB1: "PVOV = OC0B + OC1A + DO"), except on the
	/// pins of AlternateWins and the clock output, where an enabled alternate function has the pin (ATtiny24/44/84 PA5:
	/// "PVOV = three-wire • DO + not three-wire • OC1B"; PB2: "CKOUT • System Clock + not CKOUT • OC0A").
	/// </summary>
	private void CombineOverrides ()
	{
		var timerPass = _overrideMask & ~_timer2Enabled;
		var timerValue = _overrideValue | (_timer2Value & _timer2Enabled);
		var altEnabled = _altValueMask;
		var altValue = _altValue & altEnabled;
		var wins = (_alternateWins | _clockOut) & altEnabled;
		var pass = timerPass & ~altEnabled & ~wins;
		var forced = ((timerValue | altValue) & ~wins) | (altValue & wins);
		// The USI's open drain: PORTxn and its pull decide the drive, the timers (not where the function wins) the level.
		// A host's open-drain pin keeps the combination above: UpdatePins makes a high output a release.
		var openDrain = _usiOpenDrain;
		if (openDrain != 0) {
			var release = (byte)(~altEnabled | altValue);
			var level = timerValue & ~(_alternateWins & altEnabled);
			pass = (pass & ~openDrain) | (release & openDrain);
			forced = (forced & ~openDrain) | (level & openDrain);
		}
		_pass = (byte)pass;
		_forced = (byte)forced;
	}

	/// <summary>
	/// Set by Timer/Counter1 of the ATtiny25/45/85 around its call of <see cref="TimerOverridePin"/>: its outputs share
	/// PB0 and PB1 with Timer/Counter0's, and each keeps its own override, which the port ORs.
	/// </summary>
	internal bool SecondTimer;

	public Action<bool>?[] ExternalClockListeners { get; } = new Action<bool>?[8];

	// The change an ExternalClockListeners callback is told about, as UpdatePinRegister dates it
	private ulong _listenerFrom;

	/// <summary>
	/// In an <see cref="ExternalClockListeners"/> callback: the cycle from which the pin synchroniser shows the
	/// change, the cycle PINx reads it from. The timers' Tn and ICPn inputs go through the same sampling.
	/// </summary>
	internal ulong ListenerSyncedCycle => _listenerFrom == Written ? NextCycle : _listenerFrom;
	
	public Action<byte, PinOverrideMode> TimerOverridePin { get; set; }

	public GpioPort (Cpu cpu, GpioPortConfig portConfig)
	{
		_cpu = cpu;
		_portConfig = portConfig;
		_didrMask = portConfig.DIDRMask;
		_pullUpDisable = portConfig.PullUpDisable;
		_portAddress = portConfig.PORT;
		_ddrAddress = portConfig.DDR;
		_pinAddress = portConfig.PIN;
		_alternateWins = portConfig.AlternateWins;
		
		_cpu.GpioPorts.Add (this);
		_cpu.GpioByPort[_portConfig.PORT] = this;
		
		cpu.Mmio.RegisterWrite(portConfig.DDR, (value, _, _, _) => {
			var data = _cpu.Mmio.Data;
			var portValue = data[_portAddress];
			data[_ddrAddress] = value;
			WritePins (data, portValue, EffectiveDdr (value), Written);
			return true;
		});
		
		cpu.Mmio.RegisterWrite(portConfig.PORT, (value, _, _, _) => {
			var data = _cpu.Mmio.Data;
			data[_portAddress] = value;
			WritePins (data, value, EffectiveDdr (data[_ddrAddress]), Written);
			return true;
		});

		// One MCUCR hook updates every port
		if (_cpu.GpioPorts.Count == 1) {
			cpu.Mmio.RegisterWrite (Mcucr, DelegateWriteMcucr);
		}

		if (portConfig.DIDRMask != 0) {
			cpu.Mmio.RegisterWrite (portConfig.DIDR, (value, oldValue, address, mask) => {
				_cpu.Mmio.Data[address] = (byte)((oldValue & ~mask) | (value & mask));
				UpdatePinRegister (_cpu.Mmio.Data[portConfig.DDR], Written);
				return false;
			});
		}

		cpu.Mmio.RegisterWrite(portConfig.PIN, (value, _, _, mask) =>
		{
			// Writing to 1 PIN toggles PORT bits
			var data = _cpu.Mmio.Data;
			var portValue = (byte)(data[_portAddress] ^ (value & mask));
			data[_portAddress] = portValue;
			WritePins (data, portValue, EffectiveDdr (data[_ddrAddress]), Written);
			return true;
		});
		
		// External interrupts

		if (portConfig.ExternalInterrupts != null) {
			_externalInts = portConfig.ExternalInterrupts.Select (externalConfig => {
				if (externalConfig != null) {
					return new InterruptConfig (
						address: externalConfig.Interrupt,
						flagRegister: externalConfig.EIFR,
						flagMask: (byte)(1 << externalConfig.Index),
						enableRegister: externalConfig.EIMSK,
						enableMask: (byte)(1 << externalConfig.Index)
					);
				}
				return null;
			}).ToList ();
			
			AssignExternalInterrupts (portConfig.ExternalInterrupts);
		}
		// The sleep clamp matters to the asynchronous external interrupts and to the pin change interrupts
		if (portConfig.PinChange != null || portConfig.ExternalInterrupts?.Any (external => external is { EdgeNeedsIoClock: false }) == true) {
			cpu.OnSleep += ClampInputs;
			cpu.Woken += ReleaseClamp;
		}
		
		_pcint = portConfig.PinChange != null ? new InterruptConfig (
			address: portConfig.PinChange.Interrupt,
			flagRegister: portConfig.PinChange.PCIFR,
			flagMask: 1 << portConfig.PinChange.PCIE,
			enableRegister: portConfig.PinChange.PCICR,
			enableMask: 1 << portConfig.PinChange.PCIE
		) : null;
		
		if (portConfig.PinChange != null) {
			var pcifr = portConfig.PinChange.PCIFR;
			cpu.Mmio.RegisterWrite(pcifr, DelegateWritePcifr);
			
			var pcmsk = portConfig.PinChange.PCMSK;
			cpu.Mmio.RegisterWrite(pcmsk, DelegateWritePcmsk);

			// One PCICR hook serves every group it holds
			var pcicr = portConfig.PinChange.PCICR;
			if (!_cpu.GpioPorts.Exists (gpio => gpio != this && gpio._portConfig.PinChange?.PCICR == pcicr)) {
				cpu.Mmio.RegisterWrite (pcicr, DelegateWritePcicr);
			}
		}
		
		// Move here to be able to test the TimerOverridePin
		TimerOverridePin = DelegateTimerOverridePin;
		_readPinRegister = ReadPinRegister;
		var pinIo = portConfig.PIN - 0x20;
		if (pinIo is >= 0 and < 0x40) _inPinOpcode = (ushort)(0xb000 | (pinIo & 0x0f) | ((pinIo & 0x30) << 5));
		if (pinIo is >= 0 and < 0x20) _skipPinOpcode = (ushort)(0x9900 | (pinIo << 3));

		cpu.OnPeripheralReset += ResetState;
		_pinMask = cpu.Mmio.ImplementedBits (portConfig.PIN);
		cpu.Mmio.ImplementedBitsChanged += address => {
			if (address == _portConfig.PIN) UpdatePinMask ();
		};
	}

	private void UpdatePinMask ()
	{
		_pinMask = (byte)(_cpu.Mmio.ImplementedBits (_portConfig.PIN) & ~_disconnected);
		UpdatePinRegister (_cpu.Mmio.Data[_portConfig.DDR], NextCycle);
	}

	/// <summary>
	/// The pins the fuses take from the port while their registers keep what is written: <paramref name="disconnected"/>
	/// are not driven and read 0 in PINx; <paramref name="clockOut"/> is the clock output, an output whose level the
	/// port does not set (see <see cref="SelfProgrammingPeripheral"/>).
	/// </summary>
	internal void TakePins (byte disconnected, byte clockOut, byte pullUp = 0, byte noPullUp = 0, byte undriven = 0,
		byte clockInput = 0)
	{
		_clockInput = clockInput;
		// Undriven pins lose their driver (DDOE 1, DDOV 0) and keep their digital input
		var changed = (byte)(_disconnected | _clockOut | _undriven | disconnected | clockOut | undriven);
		_undriven = undriven;
		// What a listener sees before, under the old pull-up overrides
		var value = _lastValue;
		var ddr = _lastDdr;
		var before = WithPullUpOverrides (value, ddr);
		_pullUpKeep = (byte)~(pullUp | noPullUp);
		_pullUpForce = pullUp;
		// PINx of a taken pin whose input stays on reads no pull-up where the override turns it off
		_takenNoPullUp = noPullUp;
		_pullUpMask = ~(_usiNoPullUp | _adcNoPullUp | _takenNoPullUp) & 0xff;
		_disconnected = disconnected;
		_clockOut = clockOut;
		_altValue &= (byte)~clockOut;
		_pinMask = (byte)(_cpu.Mmio.ImplementedBits (_portConfig.PIN) & ~disconnected);
		OverridePins (changed, (byte)(disconnected | undriven | clockOut), clockOut, clockOut);
		// DriveOutputs told the listeners if the outputs or the direction changed; a pull-up override alone it does not see
		if (OnGpioChange == null || _lastValue != value || _lastDdr != ddr) return;
		var after = WithPullUpOverrides (value, ddr);
		if (after != before) OnGpioChange (after, before);
	}

	/// <summary>
	/// Returns the port to its reset state: every pin an input without pull-up, timer
	/// overrides released. The register bytes were already zeroed by <see cref="Cpu.Reset"/>.
	/// <see cref="OnGpioChange"/> listeners are notified so embedders see the pins go back to
	/// input; the edge callbacks (interrupts, timer clock and capture inputs) are not. Pins held by
	/// <see cref="SetPinValue"/> belong to the outside world and stay driven.
	/// </summary>
	private void ResetState ()
	{
		// The reset dropped the edges on their way
		_sampledEdges?.Clear ();
		_sampledEdgeScheduled = false;
		_overrideMask = 0xff;
		_overrideValue = 0;
		_timer2Enabled = _timer2Value = 0;
		_modulatorOc = _modulatorEnabled = 0;
		_altDdrMask = _altDdrValue = _altValueMask = _altValue = 0;
		// The fuses keep their pins through a reset: "It will also be output during reset"
		_altDdrMask = (byte)(_disconnected | _undriven | _clockOut);
		_altDdrValue = _altValueMask = _clockOut;
		CombineOverrides ();
		foreach (var external in _externalInts) {
			if (external != null) external.Constant = false;
		}
		WriteGpio (0, 0);
		// Not through UpdatePinRegister: the pins take their reset level, no edge reaches the peripherals
		_lastPin = _cpu.Mmio.Data[_portConfig.PIN] = (byte)(_pinValue & _driven & _pinMask);
		_syncFrom = 0;
		_pinChangeScheduled = false;
		_pinChangeDue = 0;
		// The reset dropped every clock event; the levels the outside world has dated are still to come
		_timedLevelScheduled = false;
		ScheduleTimedLevel ();
	}

	private void AssignExternalInterrupts (ExternalInterrupt?[] externalInts)
	{
		var eicr = new HashSet<byte> (externalInts.Select (item => item?.EICR ?? 0));
		foreach (var eicrx in eicr) {
			if (eicrx != 0)
				AttachInterruptHook (eicrx);
		}
		
		var eimsk = externalInts.FirstOrDefault (item => item != null && item.EIMSK != 0)?.EIMSK ?? 0;
		if (eimsk != 0) {
			AttachInterruptHook (eimsk, "mask");
		}
		
		var eifr = externalInts.FirstOrDefault (item => item != null && item.EIFR != 0)?.EIFR ?? 0;
		if (eifr != 0) {
			AttachInterruptHook (eifr, "flag");
		}
	}
	
	private bool DelegateWritePcifr(byte value, byte oldValue, ushort v1, byte mask)
	{
		if (_portConfig.PinChange == null) return false;
		// "The CBI and SBI instructions will only operate on the specified bit" (I/O Memory)
		value &= mask;

		foreach (var gpio in _cpu.GpioPorts) 
		{
			if (gpio._pcint != null) 
			{
				_cpu.ClearInterruptByFlag(gpio._pcint, value);
			}
		}
		return true;
	}

	private bool DelegateWritePcmsk(byte value, byte oldValue, ushort v1, byte v2)
	{
		if (_portConfig.PinChange == null || _pcint == null) return false;

		_cpu.Mmio.Data[_portConfig.PinChange.PCMSK] = value;
		// Re-evaluate only this port group's interrupt enable using PCICR (not PCMSK).
		// Previously iterated all GPIO ports with the PCMSK value, which incorrectly
		// cleared/queued other port groups' PCINT interrupts.
		_cpu.UpdateInterruptEnable(_pcint, _cpu.Mmio.Data[_portConfig.PinChange.PCICR]);
		UpdatePinRegister (_cpu.Mmio.Data[_portConfig.DDR], Written);
		return true;
	}

	private bool DelegateWritePcicr (byte value, byte oldValue, ushort address, byte mask)
	{
		_cpu.Mmio.Data[address] = value;
		foreach (var gpio in _cpu.GpioPorts) {
			if (gpio._pcint == null || gpio._portConfig.PinChange!.PCICR != address) continue;
			_cpu.UpdateInterruptEnable (gpio._pcint, value);
			gpio.UpdatePinRegister (_cpu.Mmio.Data[gpio._portConfig.DDR], Written);
		}
		return true;
	}

	private bool DelegateWriteMcucr (byte value, byte oldValue, ushort address, byte mask)
	{
		var newValue = (byte)((oldValue & ~mask) | (value & mask));
		// Only PUD: other bits of MCUCR (IVSEL, IVCE) have owners of their own, or the default write
		var pud = 0;
		foreach (var gpio in _cpu.GpioPorts) pud |= gpio._portConfig.PullUpDisable;
		_cpu.Mmio.Data[address] = (byte)((_cpu.Mmio.Data[address] & ~pud) | (newValue & pud));
		foreach (var gpio in _cpu.GpioPorts) {
			if (((newValue ^ oldValue) & gpio._portConfig.PullUpDisable) != 0) {
				gpio.UpdatePinRegister (_cpu.Mmio.Data[gpio._portConfig.DDR], Written);
			}
		}
		return false;
	}
	
	/// <summary>
	/// Set by a timer around its call of <see cref="TimerOverridePin"/> when the channel feeds the Output Compare
	/// Modulator of the ATmega2560: the channel letter, A for OC0A and C for OC1C. '\0' for any other output.
	/// </summary>
	internal char ModulatorChannel;
	// The OCnx register and the COMnx enable of each modulator input: bit 0 for OC0A, bit 1 for OC1C
	private byte _modulatorOc;
	private byte _modulatorEnabled;

	private void DelegateTimerOverridePin (byte pin, PinOverrideMode mode)
	{
		var bitMask = 1 << pin;
		if (SecondTimer) {
			var enable = mode != PinOverrideMode.None;
			var high = mode switch {
				PinOverrideMode.Set => true,
				PinOverrideMode.Clear => false,
				PinOverrideMode.Toggle => (_timer2Value & bitMask) == 0,
				PinOverrideMode.Enable => (_cpu.Mmio.Data[_portConfig.PORT] & bitMask) != 0,
				_ => false,
			};
			_timer2Enabled = (byte)(enable ? _timer2Enabled | bitMask : _timer2Enabled & ~bitMask);
			_timer2Value = (byte)(high ? _timer2Value | bitMask : _timer2Value & ~bitMask);
		} else if (ModulatorChannel != '\0') {
			OverrideModulatorInput (bitMask, ModulatorChannel == 'A' ? 1 : 2, mode);
		} else if (mode == PinOverrideMode.None) {
			_overrideMask |= (byte)bitMask;
			_overrideValue &= (byte)~bitMask;
		} else {
			_overrideMask &= (byte)~bitMask;
			switch (mode) {
				case PinOverrideMode.Enable:
					_overrideValue &= (byte)~bitMask;
					_overrideValue |= (byte)(_cpu.Mmio.Data[_portConfig.PORT] & bitMask);
					break;
				case PinOverrideMode.Set:
					_overrideValue |= (byte)bitMask;
					break;
				case PinOverrideMode.Clear:
					_overrideValue &= (byte)~bitMask;
					break;
				case PinOverrideMode.Toggle:
					_overrideValue ^= (byte)bitMask;
					break;
			}
		}

		CombineOverrides ();
		var ddrMask = _cpu.Mmio.Data[_portConfig.DDR];
		WriteGpio (_cpu.Mmio.Data[_portConfig.PORT], ddrMask);
		UpdatePinRegister (ddrMask, NextCycle);
	}

	/// <summary>
	/// OC0A and OC1C share PB7: "The outputs of the Output Compare units (OC1C and OC0A) overrides the normal PORTB7
	/// Register when one of them is enabled ... When both OC1C and OC0A are enabled at the same time, the modulator is
	/// automatically enabled", and then "the type of modulation (logical AND or OR) can be selected by the PORTB7
	/// Register" (ATmega2560 datasheet, 19.2): AND with PORTB7 = 0, OR with PORTB7 = 1 (Figure 19-3).
	/// </summary>
	private void OverrideModulatorInput (int bitMask, int input, PinOverrideMode mode)
	{
		switch (mode) {
			case PinOverrideMode.None:
				_modulatorEnabled &= (byte)~input;
				break;
			case PinOverrideMode.Enable:
				_modulatorEnabled |= (byte)input;
				// Like any other OCnx override: the register starts from the PORT bit
				_modulatorOc = (byte)((_modulatorOc & ~input) | ((_cpu.Mmio.Data[_portConfig.PORT] & bitMask) != 0 ? input : 0));
				break;
			// A level or an action comes only from a connected output (COMnx not 0): it connects the input too, with the
			// timer's OCnx register as it stands
			case PinOverrideMode.Set:
				_modulatorEnabled |= (byte)input;
				_modulatorOc |= (byte)input;
				break;
			case PinOverrideMode.Clear:
				_modulatorEnabled |= (byte)input;
				_modulatorOc &= (byte)~input;
				break;
			case PinOverrideMode.Toggle:
				_modulatorEnabled |= (byte)input;
				_modulatorOc ^= (byte)input;
				break;
		}

		// The pin reads (PORT & mask) | value: one input alone overrides PORT, both give (PORTB7 & (a ^ c)) | (a & c),
		// which is a AND c with PORTB7 clear and a OR c with it set, so a write to PORTB7 changes the modulation at once
		bool useMask, value;
		switch (_modulatorEnabled) {
			case 0:
				useMask = true;
				value = false;
				break;
			case 3:
				useMask = _modulatorOc is 1 or 2;
				value = _modulatorOc == 3;
				break;
			default:
				useMask = false;
				value = (_modulatorOc & _modulatorEnabled) != 0;
				break;
		}
		_overrideMask = (byte)(useMask ? _overrideMask | bitMask : _overrideMask & ~bitMask);
		_overrideValue = (byte)(value ? _overrideValue | bitMask : _overrideValue & ~bitMask);
	}

	// A host watches the port or one of its pins: the serial peripherals then move their pins bit by bit
	internal bool HasListeners => OnGpioChange != null || _watchers > 0;
	private int _watchers;

	/// <summary>
	/// Hands the <paramref name="pins"/> to an alternate function: in <paramref name="direction"/> the function sets the
	/// direction (an output where <paramref name="output"/> has the bit), in <paramref name="value"/> it drives the level
	/// of an output with <see cref="SetAlternateValue"/>. Pins left out of both follow DDR and PORT again.
	/// </summary>
	internal void OverridePins (byte pins, byte direction, byte output, byte value)
	{
		_altDdrMask = (byte)((_altDdrMask & ~pins) | (direction & pins));
		_altDdrValue = (byte)((_altDdrValue & ~pins) | (direction & output & pins));
		_altValueMask = (byte)((_altValueMask & ~pins) | (value & pins));
		CombineOverrides ();
		var ddr = _cpu.Mmio.Data[_portConfig.DDR];
		WriteGpio (_cpu.Mmio.Data[_portConfig.PORT], ddr);
		UpdatePinRegister (ddr, NextCycle);
	}

	/// <summary>The direction part of <see cref="OverridePins"/> alone (DDOE/DDOV), leaving the value overrides of the pins as they are.</summary>
	internal void OverrideDirection (byte pins, byte direction, byte output)
	{
		_altDdrMask = (byte)((_altDdrMask & ~pins) | (direction & pins));
		_altDdrValue = (byte)((_altDdrValue & ~pins) | (direction & output & pins));
		var ddr = _cpu.Mmio.Data[_portConfig.DDR];
		WriteGpio (_cpu.Mmio.Data[_portConfig.PORT], ddr);
		UpdatePinRegister (ddr, NextCycle);
	}

	/// <summary>The value part of <see cref="OverridePins"/> alone (PVOE), leaving the direction overrides of the pins as they are.</summary>
	internal void OverrideValue (byte pins, byte value)
	{
		_altValueMask = (byte)((_altValueMask & ~pins) | (value & pins));
		CombineOverrides ();
		var ddr = _cpu.Mmio.Data[_portConfig.DDR];
		WriteGpio (_cpu.Mmio.Data[_portConfig.PORT], ddr);
		UpdatePinRegister (ddr, NextCycle);
	}

	internal void SetAlternateValue (byte pin, bool high) => SetAlternateValues ((byte)(1 << pin), high ? (byte)0xff : (byte)0);

	// The levels of several pins in one change, as a bus puts a byte on them
	internal void SetAlternateValues (byte pins, byte levels)
	{
		var value = (byte)((_altValue & ~pins) | (levels & pins));
		if (value == _altValue) return;
		_altValue = value;
		if ((_altValueMask & pins) == 0) return;
		CombineOverrides ();
		var ddr = _cpu.Mmio.Data[_portConfig.DDR];
		WriteGpio (_cpu.Mmio.Data[_portConfig.PORT], ddr);
		UpdatePinRegister (ddr, NextCycle);
	}

	// Pins driven by a device outside the chip that a peripheral models, as SetPinValue and ReleasePin do for one pin
	internal byte DrivenPins => (byte)_driven;

	internal void DriveInputs (byte pins, byte levels)
	{
		_pinValue = (_pinValue & ~pins) | (levels & pins);
		_driven |= pins;
		UpdatePinRegister (_cpu.Mmio.Data[_portConfig.DDR], NextCycle);
	}

	internal void ReleaseInputs (byte pins)
	{
		_driven &= ~pins;
		UpdatePinRegister (_cpu.Mmio.Data[_portConfig.DDR], NextCycle);
	}

	private byte _keeper;

	/// <summary>Input pins with a bus keeper (XMBK on AD7:0): undriven and without pull-up, they keep their last level.</summary>
	internal byte Keeper {
		get => _keeper;
		set {
			_keeper = value;
			UpdatePinRegister (_cpu.Mmio.Data[_portConfig.DDR], NextCycle);
		}
	}

	// The pins whose pull-up a peripheral holds off, one mask per owner, combined into the complement the pull-up
	// line reads (an int, so that line needs no widening): a pull-up stays off while any owner holds it
	private byte _usiNoPullUp;
	private byte _adcNoPullUp;
	private int _pullUpMask = 0xff;

	/// <summary>Pins whose pull-up the ADC disables whatever PORTx says: AREF while it is the reference.</summary>
	internal byte AdcNoPullUp {
		get => _adcNoPullUp;
		set { _adcNoPullUp = value; CombineNoPullUp (); }
	}

	private void CombineNoPullUp ()
	{
		_pullUpMask = ~(_usiNoPullUp | _adcNoPullUp | _takenNoPullUp) & 0xff;
		UpdatePinRegister (_cpu.Mmio.Data[_portConfig.DDR], NextCycle);
	}

	internal bool ReadPin (byte pin) => (_cpu.Mmio.Data[_portConfig.PIN] & (1 << pin)) != 0;

	internal bool IsDdrOutput (byte pin) => (_cpu.Mmio.Data[_portConfig.DDR] & (1 << pin)) != 0;

	// Held low by SetPinValue: something outside drives the pin, a floating input does not count
	internal bool IsDrivenLow (byte pin) => (_driven & ~_pinValue & (1 << pin)) != 0;

	private byte EffectiveDdr (byte ddr) => (byte)((ddr & ~_altDdrMask) | _altDdrValue);

	public void AddListener (Action<byte, byte> listener) => OnGpioChange += listener;
	
	public void RemoveListener (Action<byte, byte> listener) => OnGpioChange -= listener;

	/// <summary>
	/// Calls <paramref name="listener"/> with the level <paramref name="pin"/> reads as an input
	/// each time that level changes, whatever the cause: the level at the pin, which the CPU reads
	/// through PINx one synchroniser delay later.
	/// </summary>
	public void AddPinInputListener (byte pin, Action<bool> listener)
	{
		_inputListeners[pin] += listener;
		_watchers++;
	}

	// The same for a peripheral of the chip, which is not someone watching the port from outside
	internal void AddPeripheralInput (byte pin, Action<bool> listener) => _inputListeners[pin] += listener;

	// What drives a pin from outside changed (SetPinValue, ReleasePin), whether its level changed or not: for a peripheral
	// that looks at who drives a pin, as the SPI does at SS, and not at its edges
	private Action?[]? _driveListeners;

	internal void AddOutsideDriveListener (byte pin, Action listener)
	{
		_driveListeners ??= new Action?[8];
		_driveListeners[pin] += listener;
	}

	private void OutsideDriveChanged (byte index, int before)
	{
		var mask = 1 << index;
		if (_driveListeners != null && (before & mask) != ((_driven & ~_pinValue) & mask)) _driveListeners[index]?.Invoke ();
	}

	public void RemovePinInputListener (byte pin, Action<bool> listener)
	{
		var before = _inputListeners[pin];
		_inputListeners[pin] -= listener;
		if (!ReferenceEquals (before, _inputListeners[pin])) _watchers--;
	}

	/// <summary>
	/// Get the state of a given pin
	/// </summary>
	/// <param name="index">Pin index to return from 0 to 7</param>
	/// <returns>inState.Low or PinState.High if the pin is set to output, PinState.Input if the pin is set
	/// to input, and PinState.InputPullUp if the pin is set to input and the internal pull-up resistor has
	/// been enabled.</returns>
	public PinState GetPinState (byte index)
	{
		var ddr = EffectiveDdr (_cpu.Mmio.Data[_portConfig.DDR]);
		var port = _cpu.Mmio.Data[_portConfig.PORT];
		var bitMask = (byte)(1 << index);
		// An override (PUOE) decides the pull-up whatever PORTxn and PUD say
		var pullUp = (_pullUpForce & bitMask) != 0 ||
			(port & _pullUpMask & _pullUpKeep & bitMask) != 0 && (_cpu.Mmio.Data[Mcucr] & _portConfig.PullUpDisable) == 0;
		var openState = pullUp ? PinState.InputPullup : PinState.Input;
		// A released open-drain output does not pull up: the bus does
		var highValue = (_openDrain & bitMask) != 0 ? PinState.Input : PinState.High;
		if ((ddr & bitMask) != 0) {
			return (_lastValue & bitMask) != 0 ? highValue : PinState.Low;
		}
		return openState;
	}

	/// <summary>
	/// Sets the input value for the given pin. This is the value that
	/// will be returned when reading from the PIN register. The pin counts as
	/// externally driven until <see cref="ReleasePin"/> is called.
	/// </summary>
	/// <param name="index">Pin index to set from 0 to 7</param>
	/// <param name="value">The value to set</param>
	public void SetPinValue (byte index, bool value)
	{
		// A dated level that is due is earlier than this one
		if (_timedLevels is { Count: > 0 }) ApplyDueLevels ();
		SetPinLevel (index, value, NextCycle);
	}

	// The level reaches the pin at the start of cycle from - 1 and PINx at from
	private void SetPinLevel (byte index, bool value, ulong from)
	{
		var drivenLow = _driven & ~_pinValue;
		var bitMask = 1 << index;
		_pinValue &= ~bitMask;
		if (value) {
			_pinValue |= bitMask;
		}
		_driven |= bitMask;
		UpdatePinRegister (_cpu.Mmio.Data[_portConfig.DDR], from);
		OutsideDriveChanged (index, drivenLow);
	}

	// Levels the host has dated ahead of this CPU, by cycle, and in the order it gave them within one cycle
	private PriorityQueue<(byte Pin, bool Value), (ulong Cycle, ulong Order)>? _timedLevels;
	private ulong _timedLevelOrder;
	private Action? _applyTimedLevel;
	// One clock event at a time serves the queue, whoever asks for it: the one for its first level
	private bool _timedLevelScheduled;
	private ClockEventHandle _timedLevelEvent;

	/// <summary>
	/// Sets the input value of a pin at a given cycle of this CPU. It is for a host that steps two chips
	/// in slices and wires a pin of one to a pin of the other: the first chip's listener dates each edge with
	/// <see cref="Cpu.EventCycle"/>, and the second chip, run over the same span afterwards, sees each edge
	/// on its own cycle instead of all of them at the start of its slice, which garbles a serial line as
	/// soon as a slice is longer than a fraction of a bit.
	/// </summary>
	/// <param name="index">Pin index to set from 0 to 7</param>
	/// <param name="value">The value to set</param>
	/// <param name="atCycle">
	/// The cycle of this CPU at which the pin takes the value. A cycle that has passed takes effect at once:
	/// PINx reads the level as of that cycle, and a listener is told now (it reads the present cycle in
	/// <see cref="Cpu.EventCycle"/>), since that is when this chip sees it.
	/// The dated values of a port are applied in the order of their cycles, whatever the order of the calls
	/// (several chips may drive pins of one port), and those of one cycle in the order of the calls. A call
	/// without a cycle, and <see cref="ReleasePin"/>, act at once and do not wait for them.
	/// </param>
	public void SetPinValue (byte index, bool value, ulong atCycle)
	{
		if (atCycle <= _cpu.Cycles && _timedLevels is not { Count: > 0 }) {
			SetPinLevel (index, value, atCycle + 1);
			return;
		}
		_timedLevels ??= new ();
		if (atCycle <= _cpu.Cycles) {
			// Passed: at once, after the waiting levels that are due before it
			_timedLevels.Enqueue ((index, value), (atCycle, _timedLevelOrder++));
			ApplyDueLevels ();
			return;
		}
		_applyTimedLevel ??= ApplyTimedLevel;
		// Due before the level the pending event waits for: that event would come too late for this one
		if (_timedLevelScheduled && _timedLevels.TryPeek (out _, out var first) && atCycle < first.Cycle) {
			_cpu.CancelClockEvent (_timedLevelEvent);
			_timedLevelScheduled = false;
		}
		_timedLevels.Enqueue ((index, value), (atCycle, _timedLevelOrder++));
		ScheduleTimedLevel ();
	}

	private void ScheduleTimedLevel ()
	{
		if (_timedLevelScheduled || _timedLevels is not { Count: > 0 }) return;
		_timedLevelScheduled = true;
		_timedLevels.TryPeek (out _, out var first);
		// On its own cycle even if that has passed (several levels fell within one instruction): each is served
		// in turn, dated by its cycle
		_timedLevelEvent = _cpu.ScheduleClockEventAt (_applyTimedLevel!, first.Cycle);
	}

	private void ApplyTimedLevel ()
	{
		_timedLevelScheduled = false;
		if (_timedLevels!.Count == 0) return;
		var (pin, value) = _timedLevels.Dequeue ();
		// A listener may date more levels, or reset the chip: both end in ScheduleTimedLevel, which serves once
		SetPinLevel (pin, value, NextCycle);
		ScheduleTimedLevel ();
	}

	// Applies, in the order of their cycles, the dated levels that are due though no clock event has served them yet
	// (the host acts between two instructions, and an event due inside the last one waits for the next Tick), each
	// dated by its own cycle
	private void ApplyDueLevels ()
	{
		_applyTimedLevel ??= ApplyTimedLevel;
		while (_timedLevels!.TryPeek (out _, out var first) && first.Cycle <= _cpu.Cycles) {
			if (_timedLevelScheduled) {
				_cpu.CancelClockEvent (_timedLevelEvent);
				_timedLevelScheduled = false;
			}
			var (pin, value) = _timedLevels.Dequeue ();
			SetPinLevel (pin, value, first.Cycle + 1);
		}
		ScheduleTimedLevel ();
	}

	/// <summary>
	/// Releases the given pin back to floating, undoing <see cref="SetPinValue"/>.
	/// While an input pin floats, the PIN register reads the internal pull-up
	/// (the PORT bit): 1 with the pull-up enabled, 0 without it.
	/// </summary>
	/// <param name="index">Pin index to release from 0 to 7</param>
	public void ReleasePin (byte index)
	{
		// A dated level that is due is earlier than the release
		if (_timedLevels is { Count: > 0 }) ApplyDueLevels ();
		var drivenLow = _driven & ~_pinValue;
		var bitMask = 1 << index;
		_driven &= ~bitMask;
		UpdatePinRegister (_cpu.Mmio.Data[_portConfig.DDR], NextCycle);
		OutsideDriveChanged (index, drivenLow);
	}
	
	// The synchroniser in front of PINx (ATmega328P datasheet 14.2.4, ATmega2560 13.2.4). Mmio.Data[PINx] holds the
	// level at the pins, which hosts and the peripherals' own inputs see at once. PINx shows a change from the cycle
	// after the next instruction starts: a write lands at the end of its instruction, the only cycle of OUT and the
	// second of SBI, CBI, ST and STS ("The internal data SRAM access is performed in two clkCPU cycles", Figure 8-4),
	// and "the delay tpd through the synchronizer is 1 system clock period" (Figure 14-4); a level from outside or
	// from a peripheral comes between two instructions and is "delayed between ½ and 1½ system clock period", one
	// here. So only that next instruction can read the old value, and only if it reads PINx in its first cycle: IN,
	// SBIC or SBIS (LD and LDS read in their second). For it alone a read hook answers with the old value.
	private byte _syncOld;
	private ulong _syncFrom;
	private bool _syncHooked;
	private readonly Func<ushort, byte> _readPinRegister;
	// IN from PINx and SBIC or SBIS on it, masked as Synchronise compares them; never matched for a PINx outside the
	// I/O space those instructions reach
	private readonly ushort _inPinOpcode = 0xffff;
	private readonly ushort _skipPinOpcode = 0xffff;

	// The change comes from a write to a register, which is being made: its date is NextCycle, worked out only where
	// it is needed (this is the path of every pin a firmware moves)
	private const ulong Written = 0;

	// "A single signal transition on the pin will be delayed between ½ and 1½ system clock period": a level that
	// reaches the pin on the cycle of the clock event being served, or now, between two instructions, reads from the
	// next cycle. A register written by an instruction is in effect from the end of the cycle that writes it, the
	// only one of OUT, the second of SBI, CBI, ST, STD and STS (Cpu.EventCycle is the cycle after): "The out
	// instruction sets the SYNC LATCH signal at the positive edge of the clock. In this case, the delay tpd through
	// the synchronizer is 1 system clock period" (Figure 14-4), so a write in cycle c reads back from c + 2.
	private ulong NextCycle => _cpu.EventCycle + 1;

	private byte ReadPinRegister (ushort address)
	{
		if (_cpu.Cycles < _syncFrom) return _syncOld;
		_syncHooked = false;
		_cpu.Mmio.RegisterRead (address, null!);
		return _cpu.Mmio.Data[address];
	}

	// The pins went from oldPin to the value in Mmio.Data: looks at the next instruction, and leaves the rest to Arm
	[MethodImpl (MethodImplOptions.AggressiveInlining)]
	private unsafe void Synchronise (byte oldPin, ulong from)
	{
		var flash = _cpu._flash;
		var words = _cpu._flashWords;
		var pc = _cpu.Pc;
		var next = pc;
		// In the hooks of a write by the instruction at pc, in cycle c, the next instruction is the reader, in c + 1
		var written = _cpu.InInstructionWrite;
		if (from == Written) {
			if (written) next++;
		}
		else if (written) {
			if (from != _cpu.Cycles + 2) return;
			next++;
		}
		// Dated in the past: every read sees it already
		else if (from != _cpu.Cycles + 1) return;
		// Otherwise the change comes before the instruction at pc, which is then the reader itself; or, from a clock
		// event served inside a load, before that load's read in this cycle
		if (!written && _cpu.ServingBeforeAccess) {
			Arm (oldPin, from);
			return;
		}
		// The program counter wraps at the end of flash
		if (next >= words) next = 0;
		var opcode = flash[next];
		// STS is the only two-word instruction that writes, and its second word is the address: of a register that
		// moves a pin, below 0x100. Looked at only then, since this runs on every edge a firmware makes.
		if (opcode < 0x100 && written && (flash[pc] & 0xfe0f) == 0x9200) {
			if (++next >= words) return;
			opcode = flash[next];
		}
		if ((opcode & 0xf60f) == _inPinOpcode || (opcode & 0xfdf8) == _skipPinOpcode) Arm (oldPin, from);
	}

	// For a peripheral that dates changes after the end of the instruction doing them (the external memory bus):
	// whether the instruction at pc reads PINx in its first cycle, and the arming of that read with the pins from
	// before changes PINx shows from cycle from
	internal unsafe bool ReadsPinInFirstCycle (uint pc)
	{
		if (pc >= _cpu._flashWords) pc = 0;
		var opcode = _cpu._flash[pc];
		return (opcode & 0xf60f) == _inPinOpcode || (opcode & 0xfdf8) == _skipPinOpcode;
	}

	internal void ArmRead (byte oldPin, ulong from) => Arm (oldPin, from);

	[MethodImpl (MethodImplOptions.NoInlining)]
	private void Arm (byte oldPin, ulong from)
	{
		// Changes that arrive together: the read sees the value from before the first of them
		if (_syncHooked && _cpu.Cycles < _syncFrom) return;
		_syncOld = oldPin;
		_syncFrom = from == Written ? NextCycle : from;
		if (_syncHooked) return;
		_syncHooked = true;
		_cpu.Mmio.RegisterRead (_portConfig.PIN, _readPinRegister);
	}

	private void UpdatePinRegister (byte ddr, ulong from) => UpdatePins (_cpu.Mmio.Data, EffectiveDdr (ddr), from);

	// A register write by the firmware: the outputs, then what PINx reads, with DDRx as the overrides leave it
	private void WritePins (byte[] data, byte port, byte ddr, ulong from)
	{
		DriveOutputs (port, ddr);
		// The direction again: a listener of the outputs may have moved an override (a chip select that makes MISO
		// an output), and what PINx reads goes by the direction as it is now
		UpdatePins (data, EffectiveDdr (data[_ddrAddress]), from);
	}

	// ddr is the effective direction (EffectiveDdr), data the data memory
	private void UpdatePins (byte[] data, byte ddr, ulong from)
	{
		var pullUps = (data[Mcucr] & _pullUpDisable) != 0 ? 0 : data[_portAddress] & _pullUpMask;
		var pulled = (pullUps | (_lastPin & _keeper)) & ~_driven;
		// An open-drain output that is not pulling low reads the line: the outside drive, or high from the bus pull-up
		var released = _openDrain & ddr & _lastValue;
		var outside = (_pinValue & _driven) | ~_driven;
		var newPin = (byte)(((((_pinValue & _driven) | pulled) & ~ddr) | (_lastValue & ddr & ~released) | (outside & released)) & ~DisabledInputs ());
		newPin &= _pinMask;
		data[_pinAddress] = newPin;
		var lastPin = _lastPin;
		if (lastPin == newPin) return;
		// Before the listeners run: one that changes a pin (a timer count driving OCnx) comes back
		// here, and must compare against this state, not find the same edge again
		_lastPin = newPin;
		Synchronise (lastPin, from);
		// The pins that changed, lowest first: one as a rule, so the loop is not over all eight
		for (var changed = (uint)(newPin ^ lastPin); changed != 0; changed &= changed - 1)
		{
			var index = System.Numerics.BitOperations.TrailingZeroCount (changed);
			var value = (newPin & (1 << index)) != 0;
			ToggleInterrupt ((byte)index, value, from);
			var listener = ExternalClockListeners[index];
			if (listener != null)
			{
				_listenerFrom = from;
				listener(value);
			}
			_inputListeners[index]?.Invoke (value);
		}
	}

	// A DIDR bit disables the digital input unless another term of the pin's row keeps it. ATmega328P Table 14-8, PC0:
	// "DIEOE = PCINT8 • PCIE1 + ADC0D", "DIEOV = PCINT8 • PCIE1"; DIDR0: "The corresponding PIN Register bit will always
	// read as zero when this bit is set". The override row gives the pad's logic and wins; the register description words
	// the common case. The ATtiny24/44/84's rows have the same form ("DIEOV = USISIE + (PCINT4 • PCIE0)", "PCINT10 •
	// PCIE1 + INT0"). The ATtiny25/45/85's and the ATtiny13A's print DIEOV as "ADC1D", "AIN0D" and so on, without the bar
	// they need (as printed, setting the DIDR bit would turn the input on): read in the same form, the terms of DIEOE but
	// the DIDR one, which are the terms KeptInputs gives. That includes INT0 on the ATtiny25/45/85's PB2 and the
	// ATtiny13A's PB1, whose rows leave it out: a pin has one digital input enable, and once the external interrupt is
	// taken as a term of it ("SLEEP is overridden for port pins enabled as external interrupt pins", with INT0's level
	// waking those chips from power-down), it is a term against DIDR as well, as the ATtiny24/44/84's PB2 prints it in
	// both DIEOE and DIEOV.
	private int DisabledInputs ()
	{
		// Most ports have no DIDR, and every write of a pin comes through here
		if (_didrMask == 0) return 0;
		var disabled = (_cpu.Mmio.Data[_portConfig.DIDR] & _didrMask) << _portConfig.DIDRShift;
		if (disabled != 0) disabled &= ~KeptInputs ();
		return disabled;
	}

	/// <summary>
	/// Works PINx out again after a register that holds a term of a pin's digital input enable has changed: the USI calls
	/// it once it has stored USISIE.
	/// </summary>
	internal void RefreshInputs () => UpdatePinRegister (_cpu.Mmio.Data[_portConfig.DDR], Written);

	// The sleep modes whose SLEEP signal clamps the inputs. Digital Input Enable and Sleep Modes names "Power-down mode,
	// Power-save mode, and Standby mode" (ATmega328P 14.2.5, ATmega2560 13.2.5); the megas' sleep chapters add extended
	// standby twice: "This mode is identical to Power-save with the exception that the Oscillator is kept running"
	// (ATmega328P 10.8, ATmega2560 11.7), and "In sleep modes where both the I/O clock (clkI/O) and the ADC clock
	// (clkADC) are stopped, the input buffers of the device will be disabled" (Port Pins, 10.10.6 and 11.9.6), which the
	// clock domain table makes four modes. The list of 14.2.5 is the one left out. The ATtinies have no extended standby
	// and their own lists (power-down on the ATtiny25/45/85, power-down and standby on the ATtiny24/44/84), within these.
	private static bool ClampsInputs (SleepMode mode) =>
		mode is SleepMode.PowerDown or SleepMode.PowerSave or SleepMode.Standby or SleepMode.ExtendedStandby;

	// The pins that read high when the clamp began
	private byte _highAtClamp;

	private void ClampInputs (byte modeBits)
	{
		if (ClampsInputs (_cpu.SleepMode)) _highAtClamp = _lastPin;
	}

	// "If a logic high level ("one") is present on an asynchronous external interrupt pin configured as "Interrupt on
	// Rising Edge, Falling Edge, or Any Logic Change on Pin" while the external interrupt is not enabled, the
	// corresponding External Interrupt Flag will be set when resuming from the above mentioned Sleep mode, as the
	// clamping in these sleep mode produces the requested logic change": falling as the clamp begins, rising as it ends
	private void ReleaseClamp ()
	{
		if (!ClampsInputs (_cpu.SleepMode)) return;
		// A pin change pin keeps its input while its interrupt is enabled (DIEOE = PCINTn • PCIEx, DIEOV = 1); otherwise
		// it was clamped, and the pin change logic, which takes that input ("PCINTn INPUT"), saw the clamp fall on a high
		// pin and rise again under one: as the external interrupt pins, its flag is set when the sleep ends
		var kept = KeptInSleep (_cpu.SleepMode);
		var clamped = ClampedPinChangePins (kept);
		if (clamped != 0 && ((_lastPin | _highAtClamp) & clamped) != 0) _cpu.SetInterruptFlag (_pcint!);
		for (byte index = 0; index < _externalInts.Count; index++) {
			var externalConfig = GetExternalInterrupt (index);
			if (externalConfig == null || externalConfig.EdgeNeedsIoClock) continue;
			// Kept by its own enable, or by another term of the pin's DIEOE: no clamp, no change
			if ((kept & (1 << index)) != 0) continue;
			var mask = 1 << index;
			var edge = (InterruptMode)((_cpu.Mmio.Data[externalConfig.EICR] >> externalConfig.IscOffset) & 0x3) switch {
				InterruptMode.RisingEdge => _lastPin & mask,
				InterruptMode.FallingEdge => _highAtClamp & mask,
				InterruptMode.Change => (_lastPin | _highAtClamp) & mask,
				_ => 0,
			};
			if (edge != 0) _cpu.SetInterruptFlag (_externalInts[index]!);
		}
	}

	private void ToggleInterrupt (byte index, bool risingEdge, ulong from)
	{
		var external = GetExternalInterruptConfig (index);
		var externalConfig = GetExternalInterrupt (index);
		
		if (external != null && externalConfig != null) {
			var enabled = (_cpu.Mmio.Data[externalConfig.EIMSK] & (1 << externalConfig.Index)) != 0;
			var configuration = (InterruptMode)((_cpu.Mmio.Data[externalConfig.EICR] >> externalConfig.IscOffset) & 0x3);
			// "Recognition of falling or rising edge interrupts ... requires the presence of an I/O clock", which
			// "is halted in all sleep modes except Idle mode": such an edge is not seen at all
			// A masked pin is clamped in the deeper sleep modes, and the edges in front of the clamp are not seen either
			if (configuration != InterruptMode.LowLevel && _cpu.IsSleeping &&
			    (externalConfig.EdgeNeedsIoClock ? _cpu.SleepMode != SleepMode.Idle : ClampsInputs (_cpu.SleepMode) && (KeptInSleep (_cpu.SleepMode) & (1 << index)) == 0)) {
				// The pin change interrupt of the same pin needs no clock
				TogglePinChangeInterrupt (index, from);
				return;
			}
			// "The value on the INT0 pin is sampled before detecting edges. If edge or toggle interrupt is selected, pulses
			// that last longer than one clock period will generate an interrupt" (ATtiny25/45/85, ATtiny24/44/84 and
			// ATtiny13A, MCUCR; ATmega2560 INT7:4, EICRB), with the I/O clock. The text gives no count; the chips' other
			// sampled inputs put an edge detector register after the port's synchroniser (the Tn pins: "The synchronized
			// (sampled) signal is then passed through the edge detector"; Figure 9-1 of the ATtiny24/44/84, the pin change
			// logic: pin_sync, then pcint_syn), so the flag is set one clock after the cycle PINx shows the level
			if (configuration != InterruptMode.LowLevel && externalConfig.EdgeNeedsIoClock) {
				external.Constant = false;
				SampleEdge (index, risingEdge, from);
				TogglePinChangeInterrupt (index, from);
				return;
			}
			var generateInterrupt = false;
			switch (configuration) {
				case InterruptMode.LowLevel:
					generateInterrupt = !risingEdge;
					break;
				case InterruptMode.Change:
					generateInterrupt = true;
					break;
				case InterruptMode.FallingEdge:
					generateInterrupt = !risingEdge;
					break;
				case InterruptMode.RisingEdge:
					generateInterrupt = risingEdge;
					break;
			}
			external.Constant = configuration == InterruptMode.LowLevel;
			if (generateInterrupt && external.Constant) {
				// INTFn always reads 0 in level mode (datasheet 13.2.3): the request has no flag
				if (enabled) _cpu.QueueInterrupt (external);
			} else if (generateInterrupt) {
				// The edge sets INTFn even while EIMSK masks it; SetInterruptFlag queues only when enabled
				_cpu.SetInterruptFlag (external);
			} else if (external.Constant) {
				_cpu.ClearInterrupt (external, true);
			}
		}
		
		TogglePinChangeInterrupt (index, from);
	}
	
	// The sampled edge detectors of the INTn pins whose edges need the I/O clock: the edges on their way, each dated by
	// the cycle its flag is set on, in the order they came, and one clock event at a time to serve them
	private List<(ulong Cycle, byte Pin, bool Rising)>? _sampledEdges;
	private bool _sampledEdgeScheduled;
	private Action? _sampledEdgeAction;

	// The edge reaches the synchronised pin on the cycle PINx shows it (from), and the detector's register one clock
	// later: its flag is set on from + 1. A change of the same pin on the same cycle undoes the one before it, a pulse
	// shorter than one clock period that no sample sees.
	private void SampleEdge (byte index, bool risingEdge, ulong from)
	{
		var due = (from == Written ? NextCycle : from) + 1;
		_sampledEdges ??= new ();
		for (var i = _sampledEdges.Count - 1; i >= 0; i--) {
			var edge = _sampledEdges[i];
			if (edge.Pin != index) continue;
			if (edge.Cycle == due) {
				_sampledEdges.RemoveAt (i);
				return;
			}
			break;
		}
		_sampledEdges.Add ((due, index, risingEdge));
		ScheduleSampledEdge ();
	}

	private void ScheduleSampledEdge ()
	{
		if (_sampledEdgeScheduled || _sampledEdges is not { Count: > 0 }) return;
		_sampledEdgeScheduled = true;
		_sampledEdgeAction ??= SampledEdge;
		// On its own cycle, which may have passed: served in turn with the other events, dated by it
		_cpu.ScheduleClockEventAt (_sampledEdgeAction, _sampledEdges[0].Cycle);
	}

	private void SampledEdge ()
	{
		_sampledEdgeScheduled = false;
		if (_sampledEdges is not { Count: > 0 }) return;
		var (_, index, rising) = _sampledEdges[0];
		_sampledEdges.RemoveAt (0);
		var externalConfig = GetExternalInterrupt (index);
		var external = GetExternalInterruptConfig (index);
		if (externalConfig != null && external != null) {
			var edge = (InterruptMode)((_cpu.Mmio.Data[externalConfig.EICR] >> externalConfig.IscOffset) & 0x3) switch {
				InterruptMode.Change => true,
				InterruptMode.RisingEdge => rising,
				InterruptMode.FallingEdge => !rising,
				_ => false,
			};
			if (edge) _cpu.SetInterruptFlag (external);
		}
		ScheduleSampledEdge ();
	}

	// The latest cycle a pin change already on its way sets PCIF on, and whether a clock event serves it
	private ulong _pinChangeDue;
	private bool _pinChangeScheduled;
	private Action? _setPinChangeFlag;

	/// <summary>
	/// Whether the sleep clamps the digital input of <paramref name="pin"/> to 0 now (SLEEP): a deep sleep, and no pin change
	/// interrupt enabled on the pin ("PCINTn • PCIEx" in DIEOE). A peripheral whose own enable also overrides SLEEP (the
	/// USI's USISIE) adds that condition itself.
	/// </summary>
	internal bool SleepClamps (byte pin) =>
		_cpu.IsSleeping && ClampsInputs (_cpu.SleepMode) && (KeptInSleep (_cpu.SleepMode) & (1 << pin)) == 0;

	// The pins whose input a clamping sleep mode leaves on: the row's terms, and a clock input's own term. ATtiny24/44/84
	// Table 10-9, PB0 with an external clock: DIEOE = EXT_CLOCK + EXT_OSC + (PCINT8 • PCIE1), DIEOV = (EXT_CLOCK •
	// PWR_DOWN barred) + (EXT_CLOCK barred • EXT_OSC barred • PCINT8 • PCIE1): on in standby whatever PCINT8 and PCIE1
	// say, off in power-down even with them set.
	private int KeptInSleep (SleepMode mode)
	{
		var kept = KeptInputs ();
		return mode == SleepMode.PowerDown ? kept & ~_clockInput : kept | _clockInput;
	}

	/// <summary>
	/// The pins whose digital input the sleep leaves on: one input per pin, enabled while any term of its DIEOE holds, and
	/// every function behind it sees the same signal. The terms: "PCINTn • PCIEx" on every pin change pin, and the external
	/// interrupt's enable on an INTn pin ("INT0 ENABLE" in the rows of the ATmega328P's PD2 and PD3 and the ATmega2560's
	/// PD3:0 and PE7:4, "+ INT0" in the ATtiny24/44/84's PB2, and "SLEEP is overridden for port pins enabled as external
	/// interrupt pins" for the ATtiny25/45/85's and the ATtiny13A's, whose rows leave the term out while INT0's level wakes
	/// them from power-down). And USISIE on the USI's pins ("+ USISIE"), read from USICR.
	/// </summary>
	private int KeptInputs ()
	{
		// USISIE read from USICR itself: the USI stores it, refuses it under PRUSI, and a reset clears it
		var kept = _portConfig.UsiPins != 0 && (_cpu.Mmio.Data[_portConfig.Usicr] & 0x80) != 0 ? _portConfig.UsiPins : 0;
		var pinChange = _portConfig.PinChange;
		if (pinChange != null && (_cpu.Mmio.Data[pinChange.PCICR] & (1 << pinChange.PCIE)) != 0)
			kept |= (_cpu.Mmio.Data[pinChange.PCMSK] >> pinChange.Offset) & pinChange.Mask;
		var externals = _portConfig.ExternalInterrupts;
		if (externals == null) return kept;
		for (var pin = 0; pin < externals.Length; pin++) {
			var external = externals[pin];
			if (external != null && (_cpu.Mmio.Data[external.EIMSK] & (1 << external.Index)) != 0) kept |= 1 << pin;
		}
		return kept;
	}

	// The pins of this port in PCMSK whose input the sleep clamps
	private int ClampedPinChangePins (int kept)
	{
		var pinChange = _portConfig.PinChange;
		if (_pcint == null || pinChange == null) return 0;
		return (_cpu.Mmio.Data[pinChange.PCMSK] >> pinChange.Offset) & pinChange.Mask & ~kept;
	}

	private void TogglePinChangeInterrupt (byte index, ulong from)
	{
		if (_pcint != null && _portConfig.PinChange != null && (_portConfig.PinChange.Mask & (1 << index)) != 0) {
			var pcmsk = _portConfig.PinChange.PCMSK;
			if ((_cpu.Mmio.Data[pcmsk] & (1 << (index + _portConfig.PinChange.Offset))) != 0) {
				// Clamped while asleep: an edge in front of the clamp is not seen
				if (_cpu.IsSleeping && SleepClamps (index)) return;
				// Figure 13-1 "Timing of pin change interrupts": PCIF rises two clocks after pin_sync, the value
				// PINx reads from cycle from
				var due = (from == Written ? NextCycle : from) + 2;
				if (due <= _cpu.Cycles) {
					_cpu.SetInterruptFlag (_pcint);
					return;
				}
				if (due > _pinChangeDue) _pinChangeDue = due;
				if (_pinChangeScheduled) return;
				_pinChangeScheduled = true;
				_setPinChangeFlag ??= SetPinChangeFlag;
				_cpu.ScheduleClockEvent (_setPinChangeFlag, (int)(due - _cpu.Cycles));
			}
		}
	}

	private void SetPinChangeFlag ()
	{
		_pinChangeScheduled = false;
		_cpu.SetInterruptFlag (_pcint!);
		// Another change came while this one was on its way: its flag is still to come
		if (_pinChangeDue <= _cpu.EventCycle) return;
		_pinChangeScheduled = true;
		// On its own cycle, which may have passed while an instruction ran: not one cycle after the event that came late
		_cpu.ScheduleClockEventAt (_setPinChangeFlag!, _pinChangeDue);
	}

	private ExternalInterrupt? GetExternalInterrupt (byte index)
	{
		if (_portConfig.ExternalInterrupts == null) {
			return null;
		}
		return _portConfig.ExternalInterrupts.Length == 0 || _portConfig.ExternalInterrupts.Length - 1 < index ? null : _portConfig.ExternalInterrupts[index];
	}
	
	private InterruptConfig? GetExternalInterruptConfig (byte index)
	{
		return _externalInts.Count == 0 || _externalInts.Count - 1 < index ? null : _externalInts[index];
	}
	
	private void AttachInterruptHook (byte register, string registerType = "other")
	{
		var isFlag = registerType == "flag";
		var isMask = registerType == "mask";
		_cpu.Mmio.RegisterWrite(register, (value, _, _, mask) =>
		{
			if (!isFlag) _cpu.Mmio.Data[register] = value;
			// SBI and CBI write one flag only: the others read as set must not be cleared by it
			else value &= mask;

			foreach (var gpio in _cpu.GpioPorts)
			{
				for (var i = 0; i < gpio._externalInts.Count; i++)
				{
					var external = gpio._externalInts[i];
					if (external == null) continue;

					var shouldClear = !external.Constant && isFlag;
            
					if (isMask) _cpu.UpdateInterruptEnable(external, value);
					if (shouldClear) _cpu.ClearInterruptByFlag(external, value);
				}
				gpio.CheckExternalInterrupts();
				// An external interrupt's enable keeps its pin's input against DIDR
				if (isMask && gpio._didrMask != 0) gpio.UpdatePinRegister (_cpu.Mmio.Data[gpio._portConfig.DDR], Written);
			}
			return true;
		});
		
	}

	public void CheckExternalInterrupts ()
	{

		for (var pin = 0; pin < 8; pin++) {
			if (pin >= (_portConfig.ExternalInterrupts?.Length ?? -1)) 
				break;
			
			var external = _portConfig.ExternalInterrupts?[pin];
			if (external == null) continue;
			var pinValue = (_lastPin & (1 << pin)) != 0;
			var eimsk = external.EIMSK;
			var index = external.Index;
			var eicr = external.EICR;
			var iscOffset = external.IscOffset;
			var request = _externalInts[pin]!;
			var lowLevel = ((_cpu.Mmio.Data[eicr] >> iscOffset) & 0x3) == (int)InterruptMode.LowLevel;
			// A level request lasts only as long as the level is selected: switching away withdraws it.
			// In level mode the flag reads 0, so an edge request left from before goes too.
			if (request.Constant || lowLevel) _cpu.ClearInterrupt (request);
			request.Constant = lowLevel;
			if ((_cpu.Mmio.Data[eimsk] & (1 << index)) == 0 || pinValue) continue;
			if (lowLevel) {
				_cpu.QueueInterrupt (request);
			}
		}
	}
	
	private void WriteGpio (byte value, byte ddr) => DriveOutputs (value, EffectiveDdr (ddr));

	// ddr is the effective direction (EffectiveDdr)
	private void DriveOutputs (byte value, byte ddr)
	{
		var output = (byte)((value & _pass) | _forced);
		var newValue = (byte)((output & ddr) | (value & ~ddr));
		var prevValue = _lastValue;
		if (newValue == prevValue && ddr == _lastDdr) return;
		_lastValue = newValue;
		_lastDdr = ddr;
		// An input shows its pull-up; the overrides of the pins the fuses take decide it there. Only worked out for a
		// listener, so that a pin write without one pays nothing for it.
		OnGpioChange?.Invoke(WithPullUpOverrides (newValue, ddr), WithPullUpOverrides (prevValue, ddr));
	}

	private byte WithPullUpOverrides (byte value, byte ddr) =>
		(byte)((value & (_pullUpKeep | ddr)) | (_pullUpForce & ~ddr));
}

/// <param name="edgeNeedsIoClock">
/// The edge modes are detected with the I/O clock, so an edge does nothing in the sleep modes that stop it
/// and only the low level wakes the chip there: INT7:4 of the ATmega2560 and INT0 of the ATtinies. False,
/// the default, for edges detected asynchronously: INT3:0 of the ATmega2560, and INT0 and INT1 of the
/// ATmega328P. For that chip the datasheets up to 2015 say the edges need the clock; Atmel's support called
/// it "a datasheet bug" (2015), and the 2020 edition says "the edge interrupt ... detected asynchronously".
/// </param>
public class ExternalInterrupt (byte eicr, byte eimsk, byte eifr, byte iscOffset, byte index, byte interrupt, bool edgeNeedsIoClock = false)
{
	public readonly byte EICR = eicr;
	public readonly byte EIMSK = eimsk;
	public readonly byte EIFR = eifr;
	
	public readonly byte IscOffset = iscOffset;
	public readonly byte Index = index;

	public readonly byte Interrupt = interrupt;

	public readonly bool EdgeNeedsIoClock = edgeNeedsIoClock;
}

public class PinChangeInterrupt (byte pcie, byte pcicr, byte pcifr, byte pcmsk, byte pinChangeInterrupt, byte mask = 0xff, byte offset = 0)
{
	public readonly byte PCIE = pcie;
	public readonly byte PCICR = pcicr;
	public readonly byte PCIFR = pcifr;
	public readonly byte PCMSK = pcmsk;
	public readonly byte Interrupt = pinChangeInterrupt;
	public readonly byte Mask = mask;
	public readonly byte Offset = offset;
}

/// <param name="pullUpDisable">The PUD bit of MCUCR (0x55): bit 4 on the ATmega328P and ATmega2560, bit 6 on the ATtiny13, x4 and x5.</param>
/// <param name="digitalInputDisable">Data address of the DIDRn register that covers pins of this port, 0 for none.</param>
/// <param name="digitalInputDisableMask">The DIDRn bits that belong to this port.</param>
/// <param name="digitalInputDisableShift">Port pin of DIDRn bit 0: pin = DIDRn bit + shift.</param>
public class GpioPortConfig (ushort pin, ushort ddr, ushort port, PinChangeInterrupt? pinChange = null, ExternalInterrupt?[]? externalInterrupts = null,
	byte pullUpDisable = 1 << 4, ushort digitalInputDisable = 0, byte digitalInputDisableMask = 0, byte digitalInputDisableShift = 0)
{
	public readonly ushort PIN = pin;
	public readonly ushort DDR = ddr;
	public readonly ushort PORT = port;

	public readonly PinChangeInterrupt? PinChange = pinChange;
	public readonly ExternalInterrupt?[]? ExternalInterrupts = externalInterrupts;

	public readonly byte PullUpDisable = pullUpDisable;
	public readonly ushort DIDR = digitalInputDisable;
	public readonly byte DIDRMask = digitalInputDisableMask;
	public readonly byte DIDRShift = digitalInputDisableShift;

	/// <summary>
	/// Pins where an enabled alternate function (the USI, a serial output) has the pin to itself instead of being ORed with
	/// the timers' outputs, as the port's override table gives it: PA5 and PA6 of the ATtiny24/44/84. 0, the default, ORs
	/// them on every pin, as the other chips' tables do. A clock output always wins.
	/// </summary>
	public byte AlternateWins { get; init; }

	/// <summary>
	/// The USI's pins on this port, whose digital input USISIE keeps in sleep and against DIDR ("+ USISIE" in their rows:
	/// PB0 and PB2 of the ATtiny25/45/85, PA4 and PA6 of the ATtiny24/44/84); 0 for none.
	/// </summary>
	public byte UsiPins { get; init; }

	/// <summary>Data address of USICR, whose USISIE (bit 7) <see cref="UsiPins"/> follow.</summary>
	public ushort Usicr { get; init; }
}

public enum PinState
{
	Low = 0,
	High = 1,
	Input = 2,
	InputPullup = 3,
}

/* This mechanism allows timers to override specific GPIO pins */
public enum PinOverrideMode {
	None,
	Enable,
	Set,
	Clear,
	Toggle,
}

public enum InterruptMode {
	LowLevel,
	Change,
	FallingEdge,
	RisingEdge,
}
