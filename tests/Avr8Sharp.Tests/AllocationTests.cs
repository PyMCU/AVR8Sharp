using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Recurring peripheral events must not allocate. Each allocation test warms a path up, repeats
/// it, and checks that the allocation counter of the thread did not move. The tests at the end
/// pin what the cached callbacks must not change: events that overlap keep their own values.
/// </summary>
[TestFixture]
public class Allocations : AvrTestBase
{
	const int Warmup = 64;
	const int Repetitions = 1000;

	// SPI
	const int SPCR = 0x4c;
	const int SPDR = 0x4e;
	const int MSTR = 0x10;
	const int SPE = 0x40;

	// TWI
	const int TWSR = 0xb9;
	const int TWDR = 0xbb;
	const int TWCR = 0xbc;
	const int TWEN = 4;
	const int TWSTO = 0x10;
	const int TWSTA = 0x20;
	const int TWEA = 0x40;
	const int TWINT = 0x80;

	// EEPROM
	const int EECR = 0x3f;
	const int EEDR = 0x40;
	const int EEARL = 0x41;
	const int EEPE = 2;
	const int EEMPE = 4;

	// ADC
	const int ADCSRA = 0x7a;
	const int ADSC = 1 << 6;
	const int ADIF = 1 << 4;

	// Watchdog
	const int MCUSR = 0x54;
	const int WDRF = 1 << 3;
	const int WDTCSR = 0x60;
	const int WDE = 1 << 3;
	const int WDCE = 1 << 4;
	const int WDIE = 1 << 6;
	const int WDIF = 1 << 7;
	const int WatchdogTimeout = 16000 * 17; // just over the shortest timeout (16 ms at 16 MHz)

	// External interrupts
	const int EIFR = 0x3c;
	const int EIMSK = 0x3d;
	const int EICRA = 0x69;
	const int INT0 = 0;
	const int PD2 = 2;
	const int PC_INT_INT0 = 2;

	// Timer 0 external clock
	const int TCCR0B = 0x45;
	const int TCNT0 = 0x46;
	const int CS00 = 1;
	const int CS01 = 2;
	const int CS02 = 4;
	const int T0 = 4; // PD4

	private SpiPeripheral _spi = null!;
	private TwiPeripheral _twi = null!;
	private TwiSlave _twiSlave = null!;
	private int _twiStatusErrors;
	private EepromPeripheral _eeprom = null!;
	private EepromMemoryBackend _eepromBackend = null!;
	private GpioPort _portD = null!;
	private UsartPeripheral _usart = null!;

	protected override void SetupPeripherals ()
	{
		_spi = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
		_twi = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
		_twiSlave = new TwiSlave (_twi);
		_twi.EventHandler = _twiSlave;
		_twiStatusErrors = 0;
		_eepromBackend = new EepromMemoryBackend (1024);
		_eeprom = new EepromPeripheral (Cpu, _eepromBackend);
		_ = new WatchdogPeripheral (Cpu, WatchdogPeripheral.WatchdogConfig, Clock);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		_ = new AdcPeripheral (Cpu, AdcPeripheral.AdcConfig);
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
	}

	// Measured here and not in the test: a loop measured inside a test method is replaced on the stack by
	// the JIT in Release builds, and that replacement is charged to the thread
	internal static void AssertNoAllocations (Action repetition, int warmup = Warmup)
	{
		for (var i = 0; i < warmup; i++) repetition ();

		// Leaves this thread without an allocation buffer. A background GC that ends inside the
		// loop would otherwise charge the unused part of that buffer (up to 8 KB) to the thread.
		GC.Collect ();
		var before = GC.GetAllocatedBytesForCurrentThread ();
		for (var i = 0; i < Repetitions; i++) repetition ();
		var allocated = GC.GetAllocatedBytesForCurrentThread () - before;

		Assert.That (allocated, Is.Zero, $"bytes allocated by {Repetitions} repetitions");
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	// Acknowledges the address, refuses the data byte and sends 0x66, completing every event at once
	private sealed class TwiSlave (TwiPeripheral twi) : ITwiEventHandler
	{
		public int Events;
		public int ConnectedTo = -1;
		public int Written = -1;
		public void Start (bool repeated) { Events++; twi.CompleteStart (); }
		public void Stop () { Events++; twi.CompleteStop (); }
		public void ConnectToSlave (byte address, bool write) { Events++; ConnectedTo = address; twi.CompleteConnect (true); }
		public void WriteByte (byte data) { Events++; Written = data; twi.CompleteWrite (false); }
		public void ReadByte (bool ack) { Events++; twi.CompleteRead (0x66); }
	}

	private void TwiEvent (int twcr, int expectedStatus)
	{
		Cpu.WriteData (TWCR, (byte)twcr);
		Cpu.Cycles++;
		Cpu.Tick (); // the event is dispatched to the handler
		Cpu.Cycles += 200; // more than the wire time of a byte (9 * 16 cycles at TWBR = 0)
		Cpu.Tick (); // TWINT is raised
		if ((Cpu.Mmio.Data[TWSR] & 0xf8) != expectedStatus) _twiStatusErrors++;
	}

	private static void StartEepromWrite (AVR8Sharp.Core.Cpu cpu, byte address, byte value)
	{
		cpu.WriteData (EEDR, value);
		cpu.WriteData (EEARL, address);
		cpu.WriteData (EECR, EEMPE);
		cpu.WriteData (EECR, EEPE);
	}

	[Test (Description = "SPI: a byte transfer, from the SPDR write to SPIF, does not allocate")]
	public void SpiTransfer ()
	{
		_spi.OnTransfer = b => b; // echo, so every byte value is received
		Cpu.WriteData (SPCR, SPE | MSTR);

		byte value = 0;
		var completed = 0;
		// 256 warm-up transfers: the SPI creates its completion callback for a byte value on first use
		AssertNoAllocations (() => {
			value++;
			Cpu.WriteData (SPDR, value);
			Cpu.Cycles += (ulong)_spi.TransferCycles;
			Cpu.Tick ();
			if (Cpu.Mmio.Data[SPDR] == value) completed++;
		}, warmup: 256);

		Assert.That (completed, Is.EqualTo (256 + Repetitions));
	}

	[Test (Description = "USART: two bytes sent back to back through the transmit buffer do not allocate")]
	public void UsartTransmitBackToBack ()
	{
		const int UCSR0B = 0xc1;
		const int UDR0 = 0xc6;
		const int TXEN = 8;
		var sent = 0;
		_usart.OnByteTransmit = _ => sent++;
		Cpu.WriteData (UCSR0B, TXEN);
		// To the first tick of txclk (every 16 cycles at UBRR = 0), where a byte goes straight to the shift register ("A
		// clock is generated each time the counter reaches zero", Internal Clock Generation); a frame is a whole number of ticks
		Cpu.Cycles += 16;
		Cpu.Tick ();

		AssertNoAllocations (() => {
			Cpu.WriteData (UDR0, 0x41); // straight to the shift register
			Cpu.WriteData (UDR0, 0x42); // waits in the buffer
			Cpu.Cycles += (ulong)_usart.CyclesPerChar;
			Cpu.Tick (); // the second byte moves to the shift register
			Cpu.Cycles += (ulong)_usart.CyclesPerChar;
			Cpu.Tick (); // the shift register goes idle
		});

		Assert.That (sent, Is.EqualTo (2 * (Warmup + Repetitions)));
	}

	[TestCase (true, Description = "TWI: a master write + read transaction does not allocate (completions deferred by the wire time)")]
	[TestCase (false, Description = "TWI: a master write + read transaction does not allocate (completions applied at once)")]
	public void TwiTransaction (bool emulateBusTiming)
	{
		_twi.EmulateBusTiming = emulateBusTiming;

		var received = 0;
		AssertNoAllocations (() => {
			TwiEvent (TWINT | TWSTA | TWEN, 0x08); // START
			Cpu.WriteData (TWDR, 0x44);
			TwiEvent (TWINT | TWEN, 0x18); // SLA+W, ACK
			Cpu.WriteData (TWDR, 0x55);
			TwiEvent (TWINT | TWEN, 0x30); // data byte out, NACK
			TwiEvent (TWINT | TWSTA | TWEN, 0x10); // repeated START
			Cpu.WriteData (TWDR, 0x45);
			TwiEvent (TWINT | TWEN, 0x40); // SLA+R, ACK
			TwiEvent (TWINT | TWEA | TWEN, 0x50); // data byte in, ACK returned
			if (Cpu.Mmio.Data[TWDR] == 0x66) received++;
			TwiEvent (TWINT | TWEN, 0x58); // data byte in, NACK returned
			TwiEvent (TWINT | TWSTO | TWEN, 0xf8); // STOP
		});

		Assert.Multiple (() => {
			Assert.That (_twiSlave.Events, Is.EqualTo (8 * (Warmup + Repetitions)));
			Assert.That (_twiStatusErrors, Is.Zero, "events that ended in an unexpected TWSR status");
			Assert.That (received, Is.EqualTo (Warmup + Repetitions));
			Assert.That (_twiSlave.ConnectedTo, Is.EqualTo (0x22));
			Assert.That (_twiSlave.Written, Is.EqualTo (0x55));
		});
	}

	[Test (Description = "EEPROM: a write, including rejected and ignored EEPE strobes, does not allocate")]
	public void EepromWrite ()
	{
		byte value = 0;
		var written = 0;
		AssertNoAllocations (() => {
			value++;
			Cpu.WriteData (EECR, EEPE); // rejected: EEMPE was not set
			StartEepromWrite (Cpu, 15, value);
			Cpu.WriteData (EECR, EEMPE);
			Cpu.WriteData (EECR, EEPE); // ignored: a write is in progress
			Cpu.Cycles += 60000; // more than the 3.4 ms of an atomic erase + write
			Cpu.Tick ();
			if (_eepromBackend.ReadMemory (15) == value) written++;
		});

		Assert.That (written, Is.EqualTo (Warmup + Repetitions));
	}

	[Test (Description = "ADC: ADSC written while the ADC is disabled does not allocate and starts nothing")]
	public void AdcConversionWhileDisabled ()
	{
		var completed = 0;
		AssertNoAllocations (() => {
			Cpu.WriteData (ADCSRA, ADSC); // ADEN clear: no conversion
			Cpu.Cycles += 1000;
			Cpu.Tick ();
			if ((Cpu.Mmio.Data[ADCSRA] & ADIF) != 0) completed++;
			Cpu.WriteData (ADCSRA, ADIF);
		});

		Assert.That (completed, Is.Zero);
	}

	[Test (Description = "EEPROM: writes after a CPU reset that dropped a write in progress do not allocate")]
	public void EepromWriteAfterReset ()
	{
		StartEepromWrite (Cpu, 15, 0xa5);
		Cpu.Reset (); // drops the completion event of that write, which the EEPROM queues again
		Cpu.Cycles += 60000;
		Cpu.Tick ();

		byte value = 0;
		var written = 0;
		AssertNoAllocations (() => {
			value++;
			StartEepromWrite (Cpu, 15, value);
			Cpu.Cycles += 60000; // more than the 3.4 ms of an atomic erase + write
			Cpu.Tick ();
			if (_eepromBackend.ReadMemory (15) == value) written++;
		});

		Assert.That (written, Is.EqualTo (Warmup + Repetitions));
	}

	[Test (Description = "TWI: transactions after a CPU reset that dropped a queued bus event do not allocate")]
	public void TwiTransactionAfterReset ()
	{
		Cpu.WriteData (TWCR, TWINT | TWSTA | TWEN); // queues the START for the next Tick
		Cpu.Reset (); // drops it

		AssertNoAllocations (() => {
			TwiEvent (TWINT | TWSTA | TWEN, 0x08); // START
			Cpu.WriteData (TWDR, 0x44);
			TwiEvent (TWINT | TWEN, 0x18); // SLA+W, ACK
			TwiEvent (TWINT | TWSTO | TWEN, 0xf8); // STOP
		});

		Assert.Multiple (() => {
			Assert.That (_twiSlave.Events, Is.EqualTo (3 * (Warmup + Repetitions)));
			Assert.That (_twiStatusErrors, Is.Zero, "events that ended in an unexpected TWSR status");
		});
	}

	[Test (Description = "Watchdog: WDTCSR writes, a timeout interrupt and a timeout reset do not allocate")]
	public void WatchdogTimeouts ()
	{
		var resets = 0;
		Cpu.OnPeripheralReset += () => resets++;

		var interrupts = 0;
		AssertNoAllocations (() => {
			// Interrupt mode: the timeout raises WDIF and the watchdog keeps running
			Cpu.WriteData (WDTCSR, WDCE | WDE);
			Cpu.WriteData (WDTCSR, WDIE);
			Cpu.Cycles += WatchdogTimeout;
			Cpu.Tick ();
			if ((Cpu.Mmio.Data[WDTCSR] & WDIF) != 0) interrupts++;

			// Disabled: the pending check is cancelled
			Cpu.WriteData (WDTCSR, WDCE | WDE);
			Cpu.WriteData (WDTCSR, 0);

			// System reset mode: the timeout resets the CPU
			Cpu.WriteData (WDTCSR, WDCE | WDE);
			Cpu.WriteData (WDTCSR, WDE);
			Cpu.Cycles += WatchdogTimeout;
			Cpu.Tick ();
		});

		Assert.Multiple (() => {
			Assert.That (interrupts, Is.EqualTo (Warmup + Repetitions));
			Assert.That (resets, Is.EqualTo (Warmup + Repetitions));
			Assert.That (Cpu.Mmio.Data[MCUSR] & WDRF, Is.EqualTo (WDRF));
		});
	}

	[Test (Description = "GPIO: EICRA/EIMSK/EIFR writes while a low-level INT0 pin is low do not allocate")]
	public void LowLevelExternalInterrupt ()
	{
		_portD.SetPinValue (PD2, false);

		AssertNoAllocations (() => {
			Cpu.WriteData (EICRA, 0); // INT0 on low level
			Cpu.WriteData (EIMSK, 1 << INT0);
			Cpu.WriteData (EIFR, 1 << INT0);
		});

		// Level-triggered: taken, and still pending once the handler has been entered
		for (var i = 0; i < 2; i++) {
			Cpu.Pc = 0;
			Cpu.Mmio.Data[SREG] = 0x80; // SREG: I-------
			Cpu.Tick ();
			Assert.That (Cpu.Pc, Is.EqualTo (PC_INT_INT0));
		}
	}

	[Test (Description = "Timer: selecting an external clock source in TCCR0B does not allocate")]
	public void TimerExternalClockSelect ()
	{
		AssertNoAllocations (() => {
			Cpu.WriteData (TCCR0B, CS02 | CS01); // count on the falling edge of T0
			Cpu.Cycles++;
			Cpu.Tick ();
			_portD.SetPinValue (T0, true);
			Cpu.Cycles++; // a pulse of one cycle: T0 "is sampled once every system clock cycle"
			Cpu.Tick ();
			_portD.SetPinValue (T0, false); // counted
			// "The synchronization and edge detector logic introduces a delay of 2.5 to 3.5 system clock cycles from
			// an edge has been applied to the T1/T0 pin to the counter is updated": counted before the switch
			Cpu.Cycles += 3;
			Cpu.Tick ();

			Cpu.WriteData (TCCR0B, CS02 | CS01 | CS00); // count on the rising edge of T0
			Cpu.Cycles++;
			Cpu.Tick ();
			_portD.SetPinValue (T0, true); // counted
			Cpu.Cycles++;
			Cpu.Tick ();
			_portD.SetPinValue (T0, false);
			Cpu.Cycles += 3;
			Cpu.Tick ();
		});

		Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (2 * (Warmup + Repetitions) & 0xff));
	}

	[Test (Description = "External memory: STS and LDS on external addresses, and SRE and XMM written again, do not allocate")]
	public void ExternalMemoryAccess ()
	{
		const int XMCRA = 0x74;
		const int XMCRB = 0x75;
		const int SRE = 0x80;
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[512], 0x2100);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortAConfig);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortCConfig);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortGConfig);
		var xmem = new ExternalMemoryPeripheral (cpu, ExternalMemoryPeripheral.Atmega2560Config);
		cpu.WriteData (XMCRA, SRE); // installs the hooks, once
		cpu.LoadProgram (new AVR8Sharp.Core.Utils.AvrAssembler ().Assemble ("sts 0x8000, r16\nlds r17, 0xff00"));
		var decoder = new AVR8Sharp.Core.Decoders.SwitchDecoder ();
		byte value = 0;
		var matched = 0;
		AssertNoAllocations (() => {
			cpu.Mmio.Data[16] = ++value;
			xmem.Memory[0xff00] = value;
			cpu.Pc = 0;
			decoder.Decode (cpu);
			decoder.Decode (cpu);
			if (xmem.Memory[0x8000] == value && cpu.Mmio.Data[17] == value) matched++;
			cpu.WriteData (XMCRB, 2);
			cpu.WriteData (XMCRB, 0);
			cpu.WriteData (XMCRA, 0);
			cpu.WriteData (XMCRA, SRE | 0x45);
		});

		Assert.That (matched, Is.EqualTo (Warmup + Repetitions));
	}

	// ── Overlapping events ────────────────────────────────────────────────────────────────
	// These pass with or without the cached callbacks. They fail if a cache shares one set of
	// values between events that are pending at the same time.

	[Test (Description = "SPI: a transfer started while another one is pending completes with its own byte")]
	public void SpiOverlappingTransfersKeepTheirBytes ()
	{
		var response = 0x11;
		_spi.OnTransfer = _ => response++;
		var half = (ulong)_spi.TransferCycles / 2;

		_spi.OnByte (0); // receives 0x11
		Cpu.Cycles += half;
		_spi.OnByte (0); // receives 0x12, half a transfer later

		Cpu.Cycles += half;
		Cpu.Tick ();
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x11));

		Cpu.Cycles += half;
		Cpu.Tick ();
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x12));
	}

	[Test (Description = "TWI: TWCR writes that pile up before the clock ticks are dispatched with their own TWCR and TWDR")]
	public void TwiOverlappingWritesKeepTheirValues ()
	{
		_twi.EmulateBusTiming = false;
		TwiEvent (TWINT | TWSTA | TWEN, 0x08); // START

		Cpu.WriteData (TWDR, 0x44);
		Cpu.WriteData (TWCR, TWINT | TWEN); // SLA+W for address 0x22
		Cpu.Mmio.Data[TWDR] = 0x56; // straight into the register: TWINT is low, a firmware write would collide
		Cpu.WriteData (TWCR, TWINT | TWEN); // data byte
		Run (1);

		Assert.Multiple (() => {
			Assert.That (_twiSlave.ConnectedTo, Is.EqualTo (0x22));
			Assert.That (_twiSlave.Written, Is.EqualTo (0x56));
		});
	}

	[Test (Description = "TWI: the clock event of a superseded completion does not complete a later event early")]
	public void TwiSupersededCompletionStaysDead ()
	{
		TwiEvent (TWINT | TWSTA | TWEN, 0x08); // START

		// SLA+W and STOP pile up: the address byte (144 cycles on the wire) is superseded by
		// the STOP (16 cycles), but its clock event stays due 145 cycles from here.
		Cpu.WriteData (TWDR, 0x44);
		Cpu.WriteData (TWCR, TWINT | TWEN);
		Cpu.WriteData (TWCR, TWINT | TWSTO | TWEN);
		Run (1 + 16);
		Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0xf8), "STOP completed");

		Run (120);
		Cpu.WriteData (TWCR, TWINT | TWSTA | TWEN); // START, dispatched 138 cycles in: on the wire until 154
		Run (1 + 10);
		Assert.That (Cpu.Mmio.Data[TWCR] & TWINT, Is.Zero, "START still on the wire when the dead event comes due");

		Run (6);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TWCR] & TWINT, Is.EqualTo (TWINT));
			Assert.That (Cpu.Mmio.Data[TWSR] & 0xf8, Is.EqualTo (0x08));
		});
	}

	[TestCase (false, Description = "EEPROM: a write started while the previous completion is due but not yet run keeps its own data")]
	[TestCase (true, Description = "EEPROM: a write started after Reset() while the previous completion is still queued keeps its own data")]
	public void EepromOverlappingWritesKeepTheirData (bool viaReset)
	{
		StartEepromWrite (Cpu, 5, 0x11);
		if (viaReset) _eeprom.Reset ();
		Cpu.Cycles += 60000; // the write is over, but the clock has not been ticked
		StartEepromWrite (Cpu, 6, 0x22);
		Cpu.Cycles += 60000;
		Cpu.Tick ();

		Assert.Multiple (() => {
			Assert.That (_eepromBackend.ReadMemory (5), Is.EqualTo (0x11));
			Assert.That (_eepromBackend.ReadMemory (6), Is.EqualTo (0x22));
		});
	}

	[Test (Description = "EEPROM: a write started by a reset handler keeps its own data when the next write starts")]
	public void EepromWriteStartedDuringResetKeepsItsData ()
	{
		// Registered before the EEPROM exists, so on a reset it runs before the EEPROM's own handlers
		var cpu = new AVR8Sharp.Core.Cpu (new ushort[FlashByteCount]);
		cpu.OnPeripheralReset += () => StartEepromWrite (cpu, 5, 0x11);
		var backend = new EepromMemoryBackend (1024);
		_ = new EepromPeripheral (cpu, backend);

		cpu.Reset ();
		cpu.Cycles += 60000; // the write is over, but the clock has not been ticked
		StartEepromWrite (cpu, 6, 0x22);
		cpu.Cycles += 60000;
		cpu.Tick ();

		Assert.Multiple (() => {
			Assert.That (backend.ReadMemory (5), Is.EqualTo (0x11));
			Assert.That (backend.ReadMemory (6), Is.EqualTo (0x22));
		});
	}
}
