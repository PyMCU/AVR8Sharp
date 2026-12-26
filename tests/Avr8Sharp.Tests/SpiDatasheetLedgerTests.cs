using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Statements of the SPI chapter of the ATmega328P datasheet (DS40002061B, chapter 19; chapter 21 of the ATmega2560,
/// word for word) that the third audit pass pinned: SS in master mode, the pin overrides, the user's MSTR after a mode
/// fault, SPI modes 1 and 2, SPR on a slave and the wake-up from idle.
/// </summary>
[TestFixture]
public class SpiDatasheetLedger : AvrTestBase
{
	const int PINB = 0x23;
	const int DDRB = 0x24;
	const int PORTB = 0x25;
	const byte SS = 2;
	const byte MOSI = 3;
	const byte MISO = 4;
	const byte SCK = 5;

	const int SPCR = 0x4c;
	const int SPSR = 0x4d;
	const int SPDR = 0x4e;
	const int SPIE = 0x80;
	const int SPE = 0x40;
	const int MSTR = 0x10;
	const int CPOL = 0x08;
	const int CPHA = 0x04;
	const int SPR1 = 0x02;
	const int SPR0 = 0x01;
	const int SPIF = 0x80;
	const int SPI2X = 0x01;

	private GpioPort _portB = null!;
	private SpiPeripheral _spi = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		_spi = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
	}

	private void Run (int cycles)
	{
		for (var i = 0; i < cycles; i++) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	[TestCase (true, Description = "SPI 19.2: \"When configured as a Master, the SPI interface has no automatic control of the SS line. This must be handled by user software\": SS, an output at PORTB2 = 1, stays high through a transfer")]
	[TestCase (false, Description = "SPI 19.2: \"When configured as a Master, the SPI interface has no automatic control of the SS line. This must be handled by user software\": SS, an output at PORTB2 = 0, stays low through a transfer")]
	public void Master_NoAutomaticControlOfSs (bool level)
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (PORTB, (byte)(level ? 1 << SS : 0));
		Cpu.WriteData (SPCR, SPE | MSTR);
		_spi.OnTransfer = null!; // bit by bit, so SCK moves on the port
		var ssEdges = 0;
		var sckEdges = 0;
		_portB.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << SS)) != 0) ssEdges++;
			if (((value ^ previous) & (1 << SCK)) != 0) sckEdges++;
		});

		Cpu.WriteData (SPDR, 0xA5);
		Run (_spi.TransferCycles + 4);

		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		Assert.That (sckEdges, Is.EqualTo (16), "the transfer ran on the pins");
		Assert.That (ssEdges, Is.Zero);
		Assert.That (_portB.GetPinState (SS), Is.EqualTo (level ? PinState.High : PinState.Low));
	}

	[Test (Description = "SPI Table 19-1, master: \"MOSI User Defined, MISO Input, SCK User Defined, SS User Defined\": MOSI, SCK and SS follow DDRB, MISO is an input with DDRB4 set")]
	public void Table19_1_Master ()
	{
		Cpu.WriteData (SPCR, SPE | MSTR);
		Cpu.WriteData (DDRB, 0);
		Assert.Multiple (() => {
			Assert.That (_portB.GetPinState (MOSI), Is.EqualTo (PinState.Input));
			Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.Input));
			Assert.That (_portB.GetPinState (SS), Is.EqualTo (PinState.Input));
			Assert.That (_portB.GetPinState (MISO), Is.EqualTo (PinState.Input));
		});
		Cpu.WriteData (PORTB, 1 << SS); // SS an input pulled up, then a high output: no mode fault
		Cpu.WriteData (DDRB, (1 << MOSI) | (1 << SCK) | (1 << SS) | (1 << MISO));
		Assert.Multiple (() => {
			Assert.That (_portB.GetPinState (MOSI), Is.EqualTo (PinState.Low));
			Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.Low));
			Assert.That (_portB.GetPinState (SS), Is.EqualTo (PinState.High));
			Assert.That (_portB.GetPinState (MISO), Is.EqualTo (PinState.Input));
			Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.EqualTo (MSTR));
		});
	}

	[Test (Description = "SPI Table 19-1, slave: \"MOSI Input, MISO User Defined, SCK Input, SS Input\"; 19.3.1: \"the Slave Select (SS) pin is always input\": MOSI, SCK and SS are inputs with DDRB set, MISO follows DDRB4")]
	public void Table19_1_Slave ()
	{
		_portB.SetPinValue (SS, false);
		Cpu.WriteData (SPCR, SPE);
		Cpu.WriteData (DDRB, (1 << MOSI) | (1 << SCK) | (1 << SS) | (1 << MISO));
		Assert.Multiple (() => {
			Assert.That (_portB.GetPinState (MOSI), Is.EqualTo (PinState.Input));
			Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.Input));
			Assert.That (_portB.GetPinState (SS), Is.EqualTo (PinState.Input));
			Assert.That (_portB.GetPinState (MISO), Is.Not.EqualTo (PinState.Input), "an output");
		});
		Cpu.WriteData (DDRB, 0);
		Assert.That (_portB.GetPinState (MISO), Is.EqualTo (PinState.Input));
	}

	[Test (Description = "Alternate Functions of Port B, SCK, MISO, MOSI and SS: \"When the pin is forced by the SPI to be an input, the pull-up can still be controlled by the PORTBn bit\" (PUOV = PORTBn . !PUD)")]
	public void ForcedInputs_KeepThePullUpOfPortb ()
	{
		Cpu.WriteData (DDRB, (1 << MOSI) | (1 << SCK) | (1 << SS) | (1 << MISO));
		Cpu.WriteData (PORTB, (1 << MOSI) | (1 << SCK) | (1 << SS) | (1 << MISO));
		Cpu.WriteData (SPCR, SPE | MSTR);
		Assert.That (_portB.GetPinState (MISO), Is.EqualTo (PinState.InputPullup), "master: MISO");

		Cpu.WriteData (SPCR, SPE);
		Assert.Multiple (() => {
			Assert.That (_portB.GetPinState (MOSI), Is.EqualTo (PinState.InputPullup), "slave: MOSI");
			Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.InputPullup), "slave: SCK");
			Assert.That (_portB.GetPinState (SS), Is.EqualTo (PinState.InputPullup), "slave: SS");
		});
		Cpu.WriteData (PORTB, 0);
		Assert.That (_portB.GetPinState (MOSI), Is.EqualTo (PinState.Input), "PORTB3 cleared: no pull-up");
	}

	[Test (Description = "SPI 19.3.2: \"If the MSTR bit has been cleared by a slave select, it must be set by the user to re-enable SPI Master mode\"; SPCR MSTR: \"The user will then have to set MSTR to re-enable SPI Master mode\": SS going high again leaves MSTR clear, a write sets it")]
	public void ModeFault_MstrStaysClearUntilTheUserSetsIt ()
	{
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI));
		_portB.SetPinValue (SS, true);
		Cpu.WriteData (SPCR, SPE | MSTR);
		_portB.SetPinValue (SS, false);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.Zero);

		_portB.SetPinValue (SS, true);
		Run (100);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.Zero, "not set again by the hardware");
		Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.Input), "still a slave");

		Cpu.WriteData (SPCR, SPE | MSTR);
		Assert.That (Cpu.Mmio.Data[SPCR] & MSTR, Is.EqualTo (MSTR));
		Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.Low), "a master again: SCK follows DDRB5");
	}

	// The master at fosc/4 (2 cycles a half period); a device on MISO sets its bits up on the edges the mode gives and the
	// test notes MOSI on the master's sampling edges, which are the slave's
	private (List<(ulong, bool)> Sck, List<bool> MosiAtSample) MasterTransfer (int mode, byte sent, byte reply)
	{
		var cpol = (mode & 2) != 0;
		var cpha = (mode & 1) != 0;
		Cpu.WriteData (DDRB, (1 << SCK) | (1 << MOSI) | (1 << SS));
		Cpu.WriteData (SPCR, (byte)(SPE | MSTR | (cpol ? CPOL : 0) | (cpha ? CPHA : 0)));
		_spi.OnTransfer = null!;
		var sck = new List<(ulong, bool)> ();
		var mosiAtSample = new List<bool> ();
		var bit = 0;
		// CPHA = 0: the first bit is on the line before the first edge
		if (!cpha) _portB.SetPinValue (MISO, (reply & 0x80) != 0);
		_portB.AddListener ((value, previous) => {
			if (((value ^ previous) & (1 << SCK)) == 0) return;
			var high = (value & (1 << SCK)) != 0;
			sck.Add ((Cpu.Cycles, high));
			var leading = high != cpol;
			if (leading == cpha) {
				// set-up edge of the device
				if (cpha) _portB.SetPinValue (MISO, (reply & (0x80 >> bit)) != 0);
				else if (++bit < 8) _portB.SetPinValue (MISO, (reply & (0x80 >> bit)) != 0);
			} else {
				mosiAtSample.Add ((value & (1 << MOSI)) != 0);
				if (cpha) bit++;
			}
		});
		Run (3);
		Cpu.WriteData (SPDR, sent);
		Run (_spi.TransferCycles);
		return (sck, mosiAtSample);
	}

	[Test (Description = "SPI Table 19-2, mode 1: \"CPOL=0, CPHA=1, Leading Edge Setup (Rising), Trailing Edge Sample (Falling)\": SCK idles low and rises at the start of each bit, MOSI changes on the rising edge and the data is taken on the falling one")]
	public void Mode1_SetupOnRising_SampleOnFalling ()
	{
		var start = Cpu.Cycles + 3;
		var (sck, mosi) = MasterTransfer (1, 0xA5, 0x3C);

		var expected = Enumerable.Range (0, 8).SelectMany (i => new[] { (start + (ulong)(4 * i), true), (start + (ulong)(4 * i + 2), false) });
		Assert.That (sck, Is.EqualTo (expected));
		Assert.That (mosi, Is.EqualTo (new[] { true, false, true, false, false, true, false, true }), "0xA5 on the falling edges");
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x3C), "MISO taken on the falling edges");
		Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.Low), "idle low");
	}

	[Test (Description = "SPI Table 19-2, mode 2: \"CPOL=1, CPHA=0, Leading Edge Sample (Falling), Trailing Edge Setup (Rising)\": SCK idles high and falls in mid-bit, the data is taken on the falling edge and MOSI changes on the rising one")]
	public void Mode2_SampleOnFalling_SetupOnRising ()
	{
		var start = Cpu.Cycles + 3;
		var (sck, mosi) = MasterTransfer (2, 0xA5, 0x3C);

		var expected = Enumerable.Range (0, 8).SelectMany (i => new[] { (start + (ulong)(4 * i + 2), false), (start + (ulong)(4 * i + 4), true) });
		Assert.That (sck, Is.EqualTo (expected));
		Assert.That (mosi, Is.EqualTo (new[] { true, false, true, false, false, true, false, true }), "0xA5 on the falling edges");
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x3C), "MISO taken on the falling edges");
		Assert.That (_portB.GetPinState (SCK), Is.EqualTo (PinState.High), "idle high");
	}

	// A slave clocked through its pins by the test as master; the master sets MOSI up and reads MISO on the set-up edge
	private int SlaveExchange (int mode, int mosi)
	{
		var cpol = (mode & 2) != 0;
		var cpha = (mode & 1) != 0;
		var miso = 0;
		for (var i = 0; i < 8; i++) {
			if (cpha) {
				_portB.SetPinValue (SCK, !cpol); // leading: set-up
				_portB.SetPinValue (MOSI, (mosi & (0x80 >> i)) != 0);
				if ((Cpu.Mmio.Data[PINB] & (1 << MISO)) != 0) miso |= 0x80 >> i;
				_portB.SetPinValue (SCK, cpol); // trailing: sample
			} else {
				_portB.SetPinValue (MOSI, (mosi & (0x80 >> i)) != 0);
				if ((Cpu.Mmio.Data[PINB] & (1 << MISO)) != 0) miso |= 0x80 >> i;
				_portB.SetPinValue (SCK, !cpol); // leading: sample
				_portB.SetPinValue (SCK, cpol); // trailing: set-up
			}
		}
		return miso;
	}

	[TestCase (1, Description = "SPI Table 19-2 and Tables 19-3, 19-4, slave in mode 1 (CPOL = 0: leading edge rising; CPHA = 1: setup on the leading edge, sample on the trailing edge): bytes cross both ways")]
	[TestCase (2, Description = "SPI Table 19-2 and Tables 19-3, 19-4, slave in mode 2 (CPOL = 1: leading edge falling; CPHA = 0: sample on the leading edge, setup on the trailing edge): bytes cross both ways")]
	public void Slave_Modes1And2_OnThePins (int mode)
	{
		var cpol = (mode & 2) != 0;
		Cpu.WriteData (DDRB, 1 << MISO);
		_portB.SetPinValue (SCK, cpol);
		_portB.SetPinValue (SS, true);
		Cpu.WriteData (SPCR, (byte)(SPE | (cpol ? CPOL : 0) | ((mode & 1) != 0 ? CPHA : 0)));
		Cpu.WriteData (SPDR, 0x96);
		_portB.SetPinValue (SS, false);

		Assert.That (SlaveExchange (mode, 0x5A), Is.EqualTo (0x96));
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x5A));
	}

	[TestCase (0, 0, Description = "SPCR SPR1, SPR0: \"These two bits control the SCK rate of the device configured as a Master. SPR1 and SPR0 have no effect on the Slave\": SPR = 00")]
	[TestCase (SPR1 | SPR0, 0, Description = "SPCR SPR1, SPR0: \"SPR1 and SPR0 have no effect on the Slave\": SPR = 11, a slave clocked at a rate of its own still takes the byte")]
	[TestCase (SPR1 | SPR0, SPI2X, Description = "SPCR SPR1, SPR0: \"SPR1 and SPR0 have no effect on the Slave\": SPR = 11 with SPI2X")]
	public void Slave_SprHasNoEffect (int spr, int spi2x)
	{
		Cpu.WriteData (DDRB, 1 << MISO);
		_portB.SetPinValue (SCK, false);
		_portB.SetPinValue (SS, false);
		Cpu.WriteData (SPSR, (byte)spi2x);
		Cpu.WriteData (SPCR, (byte)(SPE | spr));
		Cpu.WriteData (SPDR, 0xC3);

		// eight clocks four cycles apart, faster than fosc/128 or fosc/64 would give
		var miso = 0;
		for (var i = 0; i < 8; i++) {
			_portB.SetPinValue (MOSI, (0x69 & (0x80 >> i)) != 0);
			if ((Cpu.Mmio.Data[PINB] & (1 << MISO)) != 0) miso |= 0x80 >> i;
			Run (2);
			_portB.SetPinValue (SCK, true);
			Run (2);
			_portB.SetPinValue (SCK, false);
		}

		Assert.That (miso, Is.EqualTo (0xC3));
		Assert.That (Cpu.Mmio.Data[SPSR] & SPIF, Is.EqualTo (SPIF));
		Assert.That (Cpu.Mmio.Data[SPDR], Is.EqualTo (0x69));
	}

	[Test (Description = "SPI 19.1 Features: \"Wake-up from Idle Mode\": a master transfer completes in idle sleep and its interrupt wakes the CPU")]
	public void WakesTheCpuFromIdle ()
	{
		const int SMCR = 0x53;
		var cpu = new AvrCpu (new AsmProgram (@"
        RJMP main
.org 0x44
        INC r21
        RETI
main:   LDI r16, 0xD0
        OUT 0x2C, r16
        SEI
        OUT 0x2E, r16
loop:   SLEEP
        INC r20
        RJMP loop
").Compile ().Program, 8192);
		_ = new SpiPeripheral (cpu, SpiPeripheral.SpiConfig, DefaultFreq);
		cpu.Mmio.Data[SMCR] = 0x01; // SE, idle
		var decoder = new NativeLutDecoder ();
		cpu.SleepLimit = ulong.MaxValue;
		var slept = false;
		while (cpu.Cycles < 200) {
			decoder.Decode (cpu);
			cpu.Tick ();
			slept |= cpu.IsSleeping;
		}

		Assert.That (slept, Is.True, "went to sleep before the byte was out");
		Assert.That (cpu.Mmio.Data[21], Is.EqualTo (1), "the SPI vector ran");
		Assert.That (cpu.Mmio.Data[20], Is.GreaterThanOrEqualTo (1), "the main line came back from SLEEP");
	}
}
