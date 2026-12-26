using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// A timer stopped by its PRTIMn bit: "The current state of the peripheral is frozen and the I/O registers can not be
/// read or written. Resources used by the peripheral when stopping the clock will remain occupied" (ATmega328P
/// datasheet 10.9; ATmega2560 11.8: "The associated registers can not be read or written"). A write changes nothing,
/// a read gives what the register holds and moves nothing, and the outputs stay as they are.
/// </summary>
[TestFixture]
public class TimerPowerReduction : AvrTestBase
{
	const int PRR = 0x64;
	const int PRTIM1 = 1 << 3;
	const int PRTIM0 = 1 << 5;
	const int PRTIM2 = 1 << 6;

	const int TIFR0 = 0x35;
	const int TIFR1 = 0x36;
	const int GTCCR = 0x43;
	const int TCCR0A = 0x44;
	const int TCCR0B = 0x45;
	const int TCNT0 = 0x46;
	const int OCR0A = 0x47;
	const int TIMSK1 = 0x6f;
	const int TCCR1B = 0x81;
	const int TCNT1 = 0x84;
	const int TCNT1H = 0x85;
	const int OCR1A = 0x88;
	const int OCR1AH = 0x89;
	const int TCCR2B = 0xb1;
	const int TCNT2 = 0xb2;
	const int ASSR = 0xb6;

	private GpioPort _portD = null!;
	private TimerPeripheral _timer0 = null!;
	private TimerPeripheral _timer1 = null!;
	private TimerPeripheral _timer2 = null!;

	protected override void SetupPeripherals ()
	{
		_portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new GpioPort (Cpu, GpioPort.PortBConfig);
		_timer0 = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		_timer1 = new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config);
		_timer2 = new TimerPeripheral (Cpu, TimerPeripheral.Timer2Config);
		_ = new PowerReductionPeripheral (Cpu, PRR, null, null, null, _timer1.ClockGate, null, _timer0.ClockGate, _timer2.ClockGate, null);
	}

	private void RunTo (ulong cycle)
	{
		while (Cpu.Cycles < cycle) {
			Cpu.Cycles++;
			Cpu.Tick ();
		}
	}

	[Test (Description = "With PRTIM1 set, writes to TCNT1, OCR1A, TCCR1B and TIMSK1 change nothing")]
	public void WritesToAFrozenTimerChangeNothing ()
	{
		Cpu.WriteData (OCR1AH, 0);
		Cpu.WriteData (OCR1A, 100);
		Cpu.WriteData (TCCR1B, 1);
		RunTo (50);
		Cpu.WriteData (PRR, PRTIM1);
		var frozen = _timer1.DebugTCNT;

		Cpu.WriteData (TCNT1H, 0x12);
		Cpu.WriteData (TCNT1, 0x34);
		Cpu.WriteData (OCR1AH, 0);
		Cpu.WriteData (OCR1A, 200);
		Cpu.WriteData (TCCR1B, 0);
		Cpu.WriteData (TIMSK1, 0x27);
		RunTo (500);

		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[OCR1A], Is.EqualTo (100), "OCR1A");
			Assert.That (Cpu.Mmio.Data[TCCR1B], Is.EqualTo (1), "TCCR1B");
			Assert.That (Cpu.Mmio.Data[TIMSK1], Is.Zero, "TIMSK1");
			Assert.That (_timer1.DebugTCNT, Is.EqualTo (frozen), "TCNT1 stands still");
		});

		// Cleared again, it carries on from where it stopped, with the old OCR1A
		Cpu.WriteData (PRR, 0);
		RunTo (500 + (ulong)(101 - frozen));
		Assert.That (Cpu.Mmio.Data[TIFR1] & 0x02, Is.EqualTo (0x02), "OCF1A on the old OCR1A");
	}

	[Test (Description = "With PRTIM1 set TEMP is frozen too: a TCNT1H write and a TCNT1L read leave it, so the 16-bit write " +
	                     "begun before the freeze ends with its own high byte")]
	public void TempOfAFrozenTimerKeepsItsValue ()
	{
		Cpu.WriteData (TCNT1H, 0x12);
		Cpu.WriteData (PRR, PRTIM1);
		Cpu.WriteData (TCNT1H, 0x55);
		Cpu.ReadData (TCNT1);
		Cpu.WriteData (PRR, 0);
		Cpu.WriteData (TCNT1, 0x34);
		var low = Cpu.ReadData (TCNT1);
		Assert.That ((Cpu.ReadData (TCNT1H) << 8) | low, Is.EqualTo (0x1234));
	}

	[Test (Description = "With PRTIM0 set, writing ones to TIFR0 clears no flag")]
	public void FlagsOfAFrozenTimerAreNotCleared ()
	{
		Cpu.WriteData (TCCR0B, 1);
		RunTo (300);
		Assert.That (Cpu.Mmio.Data[TIFR0] & 1, Is.EqualTo (1), "TOV0 before");
		Cpu.WriteData (PRR, PRTIM0);
		Cpu.WriteData (TIFR0, 0xff);
		Assert.That (Cpu.Mmio.Data[TIFR0] & 1, Is.EqualTo (1), "TOV0 after a write while frozen");
		Cpu.WriteData (PRR, 0);
		Cpu.WriteData (TIFR0, 0xff);
		Assert.That (Cpu.Mmio.Data[TIFR0] & 1, Is.Zero, "TOV0 once running again");
	}

	[Test (Description = "Reading TCNT1 while frozen returns the frozen count and leaves the high byte latch alone")]
	public void ReadingAFrozenTimerMovesNothing ()
	{
		Cpu.WriteData (TCCR1B, 1);
		RunTo (300);
		Cpu.WriteData (PRR, PRTIM1);
		var frozen = _timer1.DebugTCNT;
		Cpu.Mmio.Data[TCNT1H] = 0xaa;
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT1), Is.EqualTo (frozen & 0xff), "TCNT1L");
			Assert.That (Cpu.Mmio.Data[TCNT1H], Is.EqualTo (0xaa), "the latch of the high byte");
		});
	}

	[Test (Description = "A frozen timer keeps its output: a write that would release OC0A changes nothing")]
	public void OutputsStayOccupied ()
	{
		Cpu.WriteData (0x2a, 1 << 6); // DDRD: OC0A (PD6) is an output
		Cpu.WriteData (OCR0A, 10);
		Cpu.WriteData (TCCR0A, 0xc0); // Set OC0A on compare match
		Cpu.WriteData (TCCR0B, 1);
		RunTo (50);
		Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High));
		Cpu.WriteData (PRR, PRTIM0);
		Cpu.WriteData (TCCR0A, 0); // Would disconnect OC0A
		Cpu.WriteData (0x2b, 0); // PORTD low
		RunTo (100);
		Assert.Multiple (() => {
			Assert.That (_portD.GetPinState (6), Is.EqualTo (PinState.High), "OC0A");
			Assert.That (Cpu.Mmio.Data[TCCR0A], Is.EqualTo (0xc0), "TCCR0A");
			Assert.That (Cpu.ReadData (TCNT0), Is.EqualTo (_timer0.DebugTCNT));
		});
	}

	[Test (Description = "With PRTIM2 set ASSR and PSRASY keep their values; PSRSYNC still resets the shared prescaler")]
	public void Timer2RegistersFrozenAndGtccrBitByBit ()
	{
		Cpu.WriteData (PRR, PRTIM2);
		Cpu.WriteData (ASSR, 0x20);
		Cpu.WriteData (TCNT2, 5);
		Cpu.WriteData (TCCR2B, 1);
		Cpu.WriteData (GTCCR, 0x83); // TSM | PSRASY | PSRSYNC
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[ASSR], Is.Zero, "ASSR");
			Assert.That (Cpu.Mmio.Data[TCNT2], Is.Zero, "TCNT2");
			Assert.That (Cpu.Mmio.Data[TCCR2B], Is.Zero, "TCCR2B");
			Assert.That (Cpu.Mmio.Data[GTCCR], Is.EqualTo (0x81), "TSM and PSRSYNC held, PSRASY left as it was");
		});
	}
}

/// <summary>The same on the ATtiny85, whose Timer/Counter0 and Timer/Counter1 share TIMSK, TIFR and GTCCR.</summary>
[TestFixture]
public class TimerPowerReductionAttiny85 : AvrTestBase
{
	const int PRR = 0x40;
	const int PRTIM1 = 1 << 3;
	const int PRTIM0 = 1 << 2;
	const int GTCCR = 0x4c;
	const int TCNT1 = 0x4f;
	const int TCCR1 = 0x50;
	const int OCR1A = 0x4e;
	const int DT1A = 0x45;
	const int TIFR = 0x58;
	const int TIMSK = 0x59;
	// Timer/Counter0: OCIE0A, OCIE0B, TOIE0 in TIMSK; Timer/Counter1: OCIE1A, OCIE1B, TOIE1
	const int Timer0Bits = 0x1a;
	const int Timer1Bits = 0x64;

	private TimerPeripheral _timer0 = null!;
	private AttinyTimer1Peripheral _timer1 = null!;

	protected override void SetupPeripherals ()
	{
		_ = new GpioPort (Cpu, new GpioPortConfig (pin: 0x36, ddr: 0x37, port: 0x38));
		// Timer0 first, as ATtiny85Simulation mounts them
		_timer0 = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config.CreateNew (
			tov: 2, ocfa: 16, ocfb: 8, toie: 2, ociea: 16, ocieb: 8,
			tccra: 0x4a, tccrb: 0x53, tcnt: 0x52, ocra: 0x49, ocrb: 0x48,
			tifr: TIFR, timsk: TIMSK));
		_timer1 = new AttinyTimer1Peripheral (Cpu);
		_ = new PowerReductionPeripheral (Cpu, PRR, null, null, _timer0.ClockGate, _timer1.ClockGate);
	}

	[Test (Description = "TIMSK: the bits of the frozen timer keep their value, the other timer's take the write")]
	public void SharedTimskFrozenBitByBit ([Values] bool freezeTimer1)
	{
		Cpu.WriteData (PRR, (byte)(freezeTimer1 ? PRTIM1 : PRTIM0));
		Cpu.WriteData (TIMSK, 0xff);
		var frozen = freezeTimer1 ? Timer1Bits : Timer0Bits;
		var running = freezeTimer1 ? Timer0Bits : Timer1Bits;
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[TIMSK] & frozen, Is.Zero, "the frozen timer's bits");
			Assert.That (Cpu.Mmio.Data[TIMSK] & running, Is.EqualTo (running), "the running timer's bits");
		});
	}

	[Test (Description = "TIFR: ones written clear the running timer's flags only")]
	public void SharedTifrFrozenBitByBit ()
	{
		Cpu.Mmio.Data[TIFR] = 0x7e;
		Cpu.WriteData (PRR, PRTIM1);
		Cpu.WriteData (TIFR, 0xff);
		Assert.That (Cpu.Mmio.Data[TIFR], Is.EqualTo (Timer1Bits));
	}

	[Test (Description = "TC1 frozen: TCNT1, TCCR1, OCR1A, DT1A and its GTCCR bits keep their values; TSM still holds PSR0")]
	public void Timer1RegistersFrozen ()
	{
		Cpu.WriteData (PRR, PRTIM1);
		Cpu.WriteData (TCNT1, 9);
		Cpu.WriteData (TCCR1, 0x91);
		Cpu.WriteData (OCR1A, 7);
		Cpu.WriteData (DT1A, 0x33);
		Cpu.WriteData (GTCCR, 0xf1); // TSM, PWM1B, COM1B, PSR0
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (TCNT1), Is.Zero, "TCNT1");
			Assert.That (Cpu.Mmio.Data[TCCR1], Is.Zero, "TCCR1");
			Assert.That (Cpu.Mmio.Data[OCR1A], Is.Zero, "OCR1A");
			Assert.That (Cpu.Mmio.Data[DT1A], Is.Zero, "DT1A");
			Assert.That (Cpu.Mmio.Data[GTCCR], Is.EqualTo (0x81), "GTCCR");
		});
	}
}
