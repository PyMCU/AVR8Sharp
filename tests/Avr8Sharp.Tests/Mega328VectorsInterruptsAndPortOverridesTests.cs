using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>ATmega328P chapters 12 to 14 (DS40002061B): the vector table, IVSEL and IVCE, the external and pin change interrupts, and the alternate functions that override the port pins.</summary>
[TestFixture]
public class Mega328VectorsInterruptsAndPortOverrides : AvrTestBase
{
	const int PINB = 0x23, DDRB = 0x24, PORTB = 0x25;
	const int PINC = 0x26, DDRC = 0x27, PORTC = 0x28;
	const int PIND = 0x29, DDRD = 0x2a, PORTD = 0x2b;
	const int PCIFR = 0x3b, EIFR = 0x3c, EIMSK = 0x3d;
	const int SPCR = 0x4c, MCUCR = 0x55, SPMCSR = 0x57;
	const int PCICR = 0x68, EICRA = 0x69, PCMSK0 = 0x6b, PCMSK1 = 0x6c, PCMSK2 = 0x6d;
	const int TCCR2A = 0xb0, TCCR2B = 0xb1, TWCR = 0xbc, UCSR0B = 0xc1;

	// ATmega328P: 16K words of flash (the base class counts words)
	protected override int FlashByteCount => 0x4000;

	GpioPort portB = null!, portC = null!, portD = null!;
	SelfProgrammingPeripheral spm = null!;

	protected override void SetupPeripherals ()
	{
		portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		portC = new GpioPort (Cpu, GpioPort.PortCConfig);
		portD = new GpioPort (Cpu, GpioPort.PortDConfig);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer1Config);
		_ = new TimerPeripheral (Cpu, TimerPeripheral.Timer2Config);
		_ = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, DefaultFreq);
		_ = new SpiPeripheral (Cpu, SpiPeripheral.SpiConfig, DefaultFreq);
		_ = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, DefaultFreq);
		spm = new SelfProgrammingPeripheral (Cpu, SelfProgrammingPeripheral.Atmega328PConfig, DefaultFreq);
		ReservedBits.Apply (Cpu.Mmio, ReservedBits.ATmega328P);
	}

	void Load (int wordAddress, string source)
	{
		var bytes = new AsmProgram (source).Compile ().Program;
		for (var i = 0; i + 1 < bytes.Length; i += 2)
			Cpu.ProgramMemory[wordAddress + i / 2] = (ushort)(bytes[i] | bytes[i + 1] << 8);
	}

	void RunToBreak (int max = 2000)
	{
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < max; i++) {
			if (Cpu.ProgramMemory[Cpu.Pc] == 0x9598) return;
			decoder.Decode (Cpu);
			Cpu.Tick ();
		}
		Assert.Fail ("no BREAK");
	}

	[Test (Description = "Table 12-6: every vector of the Uno's peripherals sits at the word address the table gives")]
	public void VectorTable ()
	{
		Assert.Multiple (() => {
			Assert.That (GpioPort.INT0.Interrupt, Is.EqualTo (0x02));
			Assert.That (GpioPort.INT1.Interrupt, Is.EqualTo (0x04));
			Assert.That (GpioPort.PCINT0.Interrupt, Is.EqualTo (0x06));
			Assert.That (GpioPort.PCINT1.Interrupt, Is.EqualTo (0x08));
			Assert.That (GpioPort.PCINT2.Interrupt, Is.EqualTo (0x0a));
			Assert.That (WatchdogPeripheral.WatchdogConfig.WatchdogInterrupt, Is.EqualTo (0x0c));
			Assert.That (TimerPeripheral.Timer2Config.ComparatorAInterrupt, Is.EqualTo (0x0e));
			Assert.That (TimerPeripheral.Timer2Config.ComparatorBInterrupt, Is.EqualTo (0x10));
			Assert.That (TimerPeripheral.Timer2Config.OverflowInterrupt, Is.EqualTo (0x12));
			Assert.That (TimerPeripheral.Timer1Config.CaptureInterrupt, Is.EqualTo (0x14));
			Assert.That (TimerPeripheral.Timer1Config.ComparatorAInterrupt, Is.EqualTo (0x16));
			Assert.That (TimerPeripheral.Timer1Config.ComparatorBInterrupt, Is.EqualTo (0x18));
			Assert.That (TimerPeripheral.Timer1Config.OverflowInterrupt, Is.EqualTo (0x1a));
			Assert.That (TimerPeripheral.Timer0Config.ComparatorAInterrupt, Is.EqualTo (0x1c));
			Assert.That (TimerPeripheral.Timer0Config.ComparatorBInterrupt, Is.EqualTo (0x1e));
			Assert.That (TimerPeripheral.Timer0Config.OverflowInterrupt, Is.EqualTo (0x20));
			Assert.That (SpiPeripheral.SpiConfig.SpiInterrupt, Is.EqualTo (0x22));
			Assert.That (UsartPeripheral.Usart0Config.RxCompleteInterrupt, Is.EqualTo (0x24));
			Assert.That (UsartPeripheral.Usart0Config.DataRegisterEmptyInterrupt, Is.EqualTo (0x26));
			Assert.That (UsartPeripheral.Usart0Config.TxCompleteInterrupt, Is.EqualTo (0x28));
			Assert.That (AdcPeripheral.AdcConfig.AdcInterrupt, Is.EqualTo (0x2a));
			Assert.That (EepromPeripheral.EepromConfig.EepromReadyInterrupt, Is.EqualTo (0x2c));
			Assert.That (AnalogComparatorPeripheral.Atmega328Config.Interrupt, Is.EqualTo (0x2e));
			Assert.That (TwiPeripheral.TwiConfig.TwiInterrupt, Is.EqualTo (0x30));
			Assert.That (SelfProgrammingPeripheral.Atmega328PConfig.SpmReadyInterrupt, Is.EqualTo (0x32));
		});
	}

	[Test (Description = "12.5.1: IVCE reads 1 after it is written and \"is cleared by hardware four cycles after it is written\"")]
	public void IvceReadsBackThenClears ()
	{
		Load (0, "ldi r16, 1\nout 0x35, r16\nin r20, 0x35\nnop\nnop\nnop\nnop\nin r21, 0x35\nbreak");
		RunToBreak ();
		Assert.That ((Cpu.Mmio.Data[20], Cpu.Mmio.Data[21]), Is.EqualTo ((1, 0)));
	}

	[Test (Description = "12.5.1: \"If IVSEL is not written, interrupts remain disabled for four cycles. The I-bit in the Status Register is unaffected\"")]
	public void IvceHoldsInterruptsFourCycles ()
	{
		// SPM ready vector (0x32) records r21, the number of INCs run before it
		Load (0x32, "in r22, 0x3f\nbreak");
		Load (0, "sei\nldi r16, 1\nldi r17, 0x80\nclr r21\nout 0x35, r16\nout 0x37, r17\ninc r21\ninc r21\ninc r21\ninc r21\ninc r21\ninc r21\nbreak");
		RunToBreak ();
		TestContext.Out.WriteLine ($"r21 = {Cpu.Mmio.Data[21]}");
		Assert.That (Cpu.Mmio.Data[21], Is.InRange (2, 3));
		Assert.That (Cpu.Mmio.Data[22] & 0x80, Is.Zero, "I cleared by the interrupt itself");
	}

	[Test (Description = "13: \"the interrupts will trigger even if the INT0 and INT1 or PCINT23...0 pins are configured as outputs\"")]
	public void OutputPinsTriggerInt0AndPcint ()
	{
		Cpu.WriteData (EICRA, 0x03);       // INT0 rising
		Cpu.WriteData (PCMSK2, 1 << 5);
		Cpu.WriteData (DDRD, (1 << 2) | (1 << 5));
		Cpu.WriteData (PORTD, (1 << 2) | (1 << 5));
		PassCycles (10);
		Assert.That ((Cpu.Mmio.Data[EIFR], Cpu.Mmio.Data[PCIFR]), Is.EqualTo ((1, 4)));
	}

	[Test (Description = "13.2.3: INTF0 \"is always cleared when INT0 is configured as a level interrupt\", also against a write of one and a low pin")]
	public void Intf0ReadsZeroInLevelMode ()
	{
		Cpu.WriteData (EICRA, 0x02);
		portD.SetPinValue (2, true);
		portD.SetPinValue (2, false);
		Assert.That (Cpu.Mmio.Data[EIFR], Is.EqualTo (1));
		Cpu.WriteData (EICRA, 0x00);
		Assert.That (Cpu.Mmio.Data[EIFR], Is.Zero, "switching to level clears it");
		Cpu.WriteData (EIFR, 1);
		portD.SetPinValue (2, true);
		portD.SetPinValue (2, false);
		Assert.That (Cpu.Mmio.Data[EIFR], Is.Zero);
	}

	[Test (Description = "Interrupts: the lower vector has the higher priority (INT0 before PCINT0)")]
	public void LowerVectorFirst ()
	{
		Cpu.WriteData (EICRA, 0x03);
		Cpu.WriteData (EIMSK, 1);
		Cpu.WriteData (PCMSK0, 1);
		Cpu.WriteData (PCICR, 1);
		portB.SetPinValue (0, true);
		PassCycles (5);
		portD.SetPinValue (2, true);
		Cpu.Mmio.Data[SREG] = 0x80;
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.EqualTo (2u));
	}

	[Test (Description = "13: PCINT14 is PC6; with RSTDISBL programmed a change on it sets PCIF1")]
	public void Pcint14OnPc6 ()
	{
		spm.HighFuse = 0x5f;
		Cpu.WriteData (PCMSK1, 0x40);
		portC.SetPinValue (6, true);
		PassCycles (5);
		Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (2));
	}

	[Test (Description = "14.2.2: \"Writing a logic one to PINxn toggles the value of PORTxn, independent on the value of DDRxn\"")]
	public void PinWriteTogglesPortOfInput ()
	{
		Cpu.WriteData (PINB, 0x21);
		Assert.That (Cpu.Mmio.Data[PORTB], Is.EqualTo (0x21));
		Cpu.WriteData (PINB, 0x01);
		Assert.That (Cpu.Mmio.Data[PORTB], Is.EqualTo (0x20));
	}

	[Test (Description = "Table 14-11: RXEN forces PD0 to an input whose pull-up PORTD0 still controls (PUOV = PORTD0 & !PUD)")]
	public void RxenKeepsPullUp ()
	{
		Cpu.WriteData (DDRD, 1);
		Cpu.WriteData (PORTD, 1);
		Cpu.WriteData (UCSR0B, 0x10);
		PassCycles (3);
		Assert.That (portD.GetPinState (0), Is.EqualTo (PinState.InputPullup));
		Assert.That (Cpu.Mmio.Data[PIND] & 1, Is.EqualTo (1));
		Cpu.WriteData (MCUCR, 0x10);
		PassCycles (3);
		Assert.That (Cpu.Mmio.Data[PIND] & 1, Is.Zero, "PUD");
	}

	[Test (Description = "Table 14-11: TXEN makes PD1 an output (DDOV 1) driven by the transmitter, idle high")]
	public void TxenDrivesPd1 ()
	{
		Cpu.WriteData (UCSR0B, 0x08);
		PassCycles (3);
		Assert.That (portD.GetPinState (1), Is.EqualTo (PinState.High));
	}

	[Test (Description = "Table 14-7: with TWEN the pull-up of PC4 and PC5 is still PORTC4/5 & !PUD")]
	public void TwenKeepsPullUps ()
	{
		Cpu.WriteData (PORTC, 0x30);
		Cpu.WriteData (TWCR, 0x04);
		PassCycles (3);
		Assert.That (Cpu.Mmio.Data[PINC] & 0x30, Is.EqualTo (0x30));
		Cpu.WriteData (MCUCR, 0x10);
		PassCycles (3);
		Assert.That (Cpu.Mmio.Data[PINC] & 0x30, Is.Zero);
	}

	[Test (Description = "Table 14-4: SPI slave forces SCK to an input, its pull-up from PORTB5")]
	public void SpiSlaveSckPullUp ()
	{
		Cpu.WriteData (DDRB, 1 << 5);
		Cpu.WriteData (PORTB, 1 << 5);
		Cpu.WriteData (SPCR, 0x40);
		PassCycles (3);
		Assert.That (Cpu.Mmio.Data[PINB] & 0x20, Is.EqualTo (0x20));
	}

	[Test (Description = "Table 14-11: PD3 OC2B output toggled by timer 2 triggers INT1 (an output pin still triggers)")]
	public void Oc2bTriggersInt1 ()
	{
		Cpu.WriteData (EICRA, 0x0c);
		Cpu.WriteData (DDRD, 1 << 3);
		Cpu.WriteData (TCCR2A, 0x30);
		Cpu.WriteData (TCCR2B, 0x40);
		PassCycles (2);
		Assert.That (Cpu.Mmio.Data[EIFR], Is.EqualTo (2));
	}
	[Test (Description = "13: \"Pin change interrupts on PCINT23...0 are detected asynchronously\": a change wakes the chip from power-down")]
	public void PinChangeWakesFromPowerDown ()
	{
		Load (0x06, "inc r21\nreti");
		Load (0x40, "ldi r16, 1\nsts 0x6b, r16\nsts 0x68, r16\nldi r16, 0x05\nout 0x33, r16\nsei\nloop: sleep\ninc r20\nrjmp loop");
		Cpu.Pc = 0x40;
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 50; i++) { decoder.Decode (Cpu); Cpu.Tick (); }
		Assert.That (Cpu.IsSleeping, Is.True);
		portB.SetPinValue (0, true);
		Cpu.SleepLimit = ulong.MaxValue;
		for (var i = 0; i < 200; i++) { decoder.Decode (Cpu); Cpu.Tick (); }
		Cpu.SleepLimit = 0;
		Assert.That (Cpu.Mmio.Data[21], Is.EqualTo (1));
	}

	[Test (Description = "14.3.1: CLKO \"will also be output during reset\" (CKOUT programmed)")]
	public void ClkoOutputDuringReset ()
	{
		spm.LowFuse = 0xbf;
		Cpu.Reset ();
		Assert.That (portB.GetPinState (0), Is.Not.EqualTo (PinState.Input));
	}
	[Test (Description = "12.5.1: interrupts \"remain disabled until after the instruction following the write to IVSEL\"")]
	public void IvselWriteRunsTheNextInstruction ()
	{
		// IVSEL set: the SPM ready vector is 0x3F00 + 0x32
		Load (0x3f32, "break");
		Load (0, "sei\nldi r16, 1\nldi r17, 0x80\nldi r18, 2\nclr r21\nout 0x35, r16\nout 0x37, r17\nout 0x35, r18\ninc r21\ninc r21\ninc r21\nbreak");
		RunToBreak ();
		Assert.That ((Cpu.Pc, Cpu.Mmio.Data[21]), Is.EqualTo ((0x3f32u, (byte)1)));
	}
}
