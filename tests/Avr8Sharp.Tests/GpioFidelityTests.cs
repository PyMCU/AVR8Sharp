using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

[TestFixture]
public class GpioFidelity : AvrTestBase
{
	// ATmega328P registers
	const int PINB = 0x23;
	const int DDRB = 0x24;
	const int PORTB = 0x25;
	const int PINC = 0x26;
	const int PIND = 0x29;
	const int PCIFR = 0x3b;
	const int EIFR = 0x3c;
	const int EIMSK = 0x3d;
	const int MCUCR = 0x55;
	const int PCICR = 0x68;
	const int EICRA = 0x69;
	const int PCMSK0 = 0x6b;
	const int PCMSK1 = 0x6c;
	const int DIDR0 = 0x7e;
	const int DIDR1 = 0x7f;
	const int PUD = 1 << 4;

	// Vectors (word addresses)
	const int VectorInt0 = 2;
	const int VectorPcint0 = 6;

	private GpioPort portB = null!;
	private GpioPort portC = null!;
	private GpioPort portD = null!;

	protected override void SetupPeripherals ()
	{
		portB = new GpioPort (Cpu, GpioPort.PortBConfig);
		portC = new GpioPort (Cpu, GpioPort.PortCConfig);
		portD = new GpioPort (Cpu, GpioPort.PortDConfig);
	}

	private void TickWithInterruptsEnabled ()
	{
		Cpu.Mmio.Data[SREG] = 0x80;
		Cpu.Tick ();
	}

	// Fix 1: PCICR and EIMSK

	[Test (Description = "A PCIF0 set while PCIE0 is clear runs its vector as soon as PCIE0 is set")]
	public void PendingPinChangeRunsWhenPcieIsSet ()
	{
		Cpu.WriteData (PCMSK0, 1 << 3);
		portB.SetPinValue (3, true);
		PassCycles (HostLevelToPcif);
		Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (1));
		TickWithInterruptsEnabled ();
		Assert.That (Cpu.Pc, Is.EqualTo (0));

		Cpu.WriteData (PCICR, 1);
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.EqualTo (VectorPcint0));
	}

	[Test (Description = "Clearing PCIE0 masks a pending pin change request and keeps its flag")]
	public void ClearingPcieMasksPendingPinChange ()
	{
		Cpu.WriteData (PCICR, 1);
		Cpu.WriteData (PCMSK0, 1 << 3);
		portB.SetPinValue (3, true);
		PassCycles (HostLevelToPcif);
		Cpu.WriteData (PCICR, 0);
		TickWithInterruptsEnabled ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Pc, Is.EqualTo (0));
			Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (1));
		});
	}

	[Test (Description = "An INTF0 set while INT0 is masked runs its vector as soon as EIMSK enables it")]
	public void PendingInt0RunsWhenEimskIsSet ()
	{
		Cpu.WriteData (EICRA, 0x03);
		portD.SetPinValue (2, true);
		TickWithInterruptsEnabled ();
		Assert.That (Cpu.Pc, Is.EqualTo (0));

		Cpu.WriteData (EIMSK, 1);
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.EqualTo (VectorInt0));
	}

	[Test (Description = "Clearing INT0 in EIMSK masks a pending edge request and keeps its flag")]
	public void ClearingEimskMasksPendingInt0 ()
	{
		Cpu.WriteData (EIMSK, 1);
		Cpu.WriteData (EICRA, 0x03);
		portD.SetPinValue (2, true);
		Cpu.WriteData (EIMSK, 0);
		TickWithInterruptsEnabled ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Pc, Is.EqualTo (0));
			Assert.That (Cpu.Mmio.Data[EIFR], Is.EqualTo (1));
		});
	}

	// Fix 2: INTFn whatever EIMSK says

	[Test (Description = "A rising edge on INT0 sets INTF0 while INT0 is masked")]
	public void Int0EdgeSetsFlagWhileMasked ()
	{
		Cpu.WriteData (EICRA, 0x03);
		portD.SetPinValue (2, true);
		Assert.That (Cpu.Mmio.Data[EIFR], Is.EqualTo (1));
	}

	[Test (Description = "A low level on a masked INT0 sets no flag and requests nothing")]
	public void Int0LowLevelWhileMaskedSetsNothing ()
	{
		portD.SetPinValue (2, true);
		portD.SetPinValue (2, false);
		TickWithInterruptsEnabled ();
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[EIFR], Is.EqualTo (0));
			Assert.That (Cpu.Pc, Is.EqualTo (0));
		});
	}

	// Fix 3: PUD

	[Test (Description = "With PUD set an input with its PORT bit set floats and reads 0")]
	public void PullUpDisableFloatsPulledUpInput ()
	{
		Cpu.WriteData (PORTB, 0x01);
		Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.EqualTo (1));

		Cpu.WriteData (MCUCR, PUD);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.EqualTo (0));
			Assert.That (portB.GetPinState (0), Is.EqualTo (PinState.Input));
		});

		Cpu.WriteData (MCUCR, 0);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.EqualTo (1));
			Assert.That (portB.GetPinState (0), Is.EqualTo (PinState.InputPullup));
		});
	}

	[Test (Description = "PUD does not change an output pin")]
	public void PullUpDisableLeavesOutputs ()
	{
		Cpu.WriteData (DDRB, 0x01);
		Cpu.WriteData (PORTB, 0x01);
		Cpu.WriteData (MCUCR, PUD);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.EqualTo (1));
			Assert.That (portB.GetPinState (0), Is.EqualTo (PinState.High));
		});
	}

	[Test (Description = "Setting PUD under a pulled-up PCINT pin is a falling edge")]
	public void PullUpDisableRaisesPinChange ()
	{
		Cpu.WriteData (PORTB, 0x08);
		Cpu.WriteData (PCMSK0, 1 << 3);
		Cpu.WriteData (MCUCR, PUD);
		PassCycles (HostWriteToPcif);
		Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (1));
	}

	// Fix 4: input level listeners

	[Test (Description = "Input listeners see host drive, release, pull-up and the firmware output")]
	public void PinInputListenerSeesEveryCause ()
	{
		var levels = new List<bool> ();
		portB.AddPinInputListener (0, levels.Add);

		portB.SetPinValue (0, true);
		portB.SetPinValue (0, true);
		portB.ReleasePin (0);
		Cpu.WriteData (PORTB, 0x01);
		Cpu.WriteData (MCUCR, PUD);
		Cpu.WriteData (DDRB, 0x01);
		Cpu.WriteData (PORTB, 0x00);

		Assert.That (levels, Is.EqualTo (new[] { true, false, true, false, true, false }));
	}

	[Test (Description = "Several input listeners share a pin and each can be removed")]
	public void PinInputListenersShareAPin ()
	{
		var first = 0;
		var second = 0;
		Action<bool> a = _ => first++;
		Action<bool> b = _ => second++;
		portB.AddPinInputListener (2, a);
		portB.AddPinInputListener (2, b);
		portB.SetPinValue (2, true);
		portB.RemovePinInputListener (2, a);
		portB.SetPinValue (2, false);
		portB.SetPinValue (3, true);
		Assert.Multiple (() => {
			Assert.That (first, Is.EqualTo (1));
			Assert.That (second, Is.EqualTo (2));
		});
	}

	[Test (Description = "The external clock listener keeps working beside an input listener")]
	public void ExternalClockListenerStillCalled ()
	{
		var clock = 0;
		var input = 0;
		portB.ExternalClockListeners[2] = _ => clock++;
		portB.AddPinInputListener (2, _ => input++);
		portB.SetPinValue (2, true);
		Assert.Multiple (() => {
			Assert.That (clock, Is.EqualTo (1));
			Assert.That (input, Is.EqualTo (1));
		});
	}

	[Test (Description = "A pin change with an input listener allocates nothing")]
	public void PinInputListenerAllocatesNothing ()
	{
		var count = 0;
		portB.AddPinInputListener (0, _ => count++);
		portB.AddPinInputListener (0, _ => count++);

		Allocations.AssertNoAllocations (() => {
			portB.SetPinValue (0, true);
			portB.SetPinValue (0, false);
		});

		Assert.That (count, Is.GreaterThan (0));
	}

	// Fix 5: DIDR

	[Test (Description = "A DIDR0 bit makes its PINC bit read 0 while the pin is driven high")]
	public void Didr0DisablesPortCInput ()
	{
		portC.SetPinValue (0, true);
		portC.SetPinValue (5, true);
		Cpu.WriteData (DIDR0, 0x01);
		Assert.That (Cpu.Mmio.Data[PINC], Is.EqualTo (0x20));
		Cpu.WriteData (DIDR0, 0x00);
		Assert.That (Cpu.Mmio.Data[PINC], Is.EqualTo (0x21));
	}

	[Test (Description = "DIDR1 AIN0D and AIN1D disable PD6 and PD7 only")]
	public void Didr1DisablesPd6AndPd7 ()
	{
		Cpu.WriteData (0x2b, 0xff);
		Cpu.WriteData (DIDR1, 0x03);
		Assert.That (Cpu.Mmio.Data[PIND], Is.EqualTo (0x3f));
	}

	[Test (Description = "A disabled input reads 0 whatever its pull-up, and enabling it is a rising edge")]
	public void DidrClampsPullUpAndEnablingIsAnEdge ()
	{
		var levels = new List<bool> ();
		portC.AddPinInputListener (1, levels.Add);
		Cpu.WriteData (DIDR0, 0x02);
		Cpu.WriteData (0x28, 0x02);
		Assert.That (Cpu.Mmio.Data[PINC] & 2, Is.EqualTo (0));
		Cpu.WriteData (DIDR0, 0x00);
		Assert.That (levels, Is.EqualTo (new[] { true }));
	}

	// DIEOE = PCINTn * PCIE1 + ADCnD, DIEOV = PCINTn * PCIE1 (ATmega328P Table 13-6 and 13-7)
	[Test (Description = "An enabled pin change interrupt keeps the digital input of a DIDR pin")]
	public void PinChangeKeepsDidrInputEnabled ()
	{
		Cpu.WriteData (DIDR0, 0x01);
		Cpu.WriteData (PCMSK1, 0x01);
		portC.SetPinValue (0, true);
		Assert.That (Cpu.Mmio.Data[PINC] & 1, Is.EqualTo (0));
		Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (0));

		Cpu.WriteData (PCICR, 0x02);
		PassCycles (HostWriteToPcif);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[PINC] & 1, Is.EqualTo (1));
			Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (0x02));
		});
	}

	// "Note that, unlike most other AVRs, the CBI and SBI instructions will only operate on the specified bit, and can
	// therefore be used on registers containing such Status Flags" (ATmega328P, 8.5 I/O Memory)
	[Test (Description = "SBI EIFR,0 clears INTF0 alone and CBI EIFR,0 clears no flag")]
	public void SbiAndCbiOnEifrTouchOnlyTheirBit ()
	{
		Cpu.WriteData (EICRA, 0x05); // any logical change on INT0 and INT1
		portD.SetPinValue (2, true);
		portD.SetPinValue (3, true);
		Assert.That (Cpu.Mmio.Data[EIFR], Is.EqualTo (0x03));

		Opcodes.CBI (Cpu, 0x98e0); // CBI EIFR, 0
		Assert.That (Cpu.Mmio.Data[EIFR], Is.EqualTo (0x03), "EIFR after CBI EIFR, 0");
		Opcodes.SBI (Cpu, 0x9ae0); // SBI EIFR, 0
		Assert.That (Cpu.Mmio.Data[EIFR], Is.EqualTo (0x02), "EIFR after SBI EIFR, 0");
	}

	[Test (Description = "SBI PCIFR,0 clears PCIF0 alone and CBI PCIFR,0 clears no flag")]
	public void SbiAndCbiOnPcifrTouchOnlyTheirBit ()
	{
		Cpu.WriteData (PCMSK0, 0x01);
		Cpu.WriteData (PCMSK1, 0x01);
		portB.SetPinValue (0, true);
		portC.SetPinValue (0, true);
		PassCycles (HostLevelToPcif);
		Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (0x03));

		Opcodes.CBI (Cpu, 0x98d8); // CBI PCIFR, 0
		Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (0x03), "PCIFR after CBI PCIFR, 0");
		Opcodes.SBI (Cpu, 0x9ad8); // SBI PCIFR, 0
		Assert.That (Cpu.Mmio.Data[PCIFR], Is.EqualTo (0x02), "PCIFR after SBI PCIFR, 0");
	}
}

[TestFixture]
public class GpioFidelityMega2560 : AvrTestBase
{
	protected override void SetupPeripherals ()
	{
		new GpioPort (Cpu, GpioPort.Mega2560PortEConfig);
		new GpioPort (Cpu, GpioPort.Mega2560PortFConfig);
		new GpioPort (Cpu, GpioPort.Mega2560PortKConfig);
	}

	[Test (Description = "ATmega2560: DIDR2 disables Port K and DIDR1 disables PE2 and PE3")]
	public void Mega2560DigitalInputDisable ()
	{
		Cpu.WriteData (0x2e, 0xff);
		Cpu.WriteData (0x31, 0xff);
		Cpu.WriteData (0x108, 0xff);
		Cpu.WriteData (0x7d, 0x81);
		Cpu.WriteData (0x7e, 0x10);
		Cpu.WriteData (0x7f, 0x03);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[0x106], Is.EqualTo (0x7e));
			Assert.That (Cpu.Mmio.Data[0x2f], Is.EqualTo (0xef));
			Assert.That (Cpu.Mmio.Data[0x2c], Is.EqualTo (0xf3));
		});
	}
}

/// <summary>ATtiny85 Port B: GIMSK and GIFR are shared by INT0 and the pin change group, PUD is MCUCR bit 6.</summary>
[TestFixture]
public class GpioFidelityTiny85 : AvrTestBase
{
	const int PINB = 0x36;
	const int PORTB = 0x38;
	const int PCMSK = 0x35;
	const int DIDR0 = 0x34;
	const int MCUCR = 0x55;
	const int GIFR = 0x5a;
	const int GIMSK = 0x5b;

	private static readonly GpioPortConfig Config = new (
		pin: 0x36, ddr: 0x37, port: 0x38,
		pinChange: new PinChangeInterrupt (pcie: 5, pcicr: 0x5B, pcifr: 0x5A, pcmsk: 0x35, pinChangeInterrupt: 2, mask: 0x3F, offset: 0),
		externalInterrupts: [null, null, new ExternalInterrupt (eicr: 0x55, iscOffset: 0, eimsk: 0x5B, eifr: 0x5A, index: 6, interrupt: 1)],
		pullUpDisable: 1 << 6,
		digitalInputDisable: 0x34, digitalInputDisableMask: 0x3f);

	private GpioPort portB = null!;

	protected override void SetupPeripherals ()
	{
		portB = new GpioPort (Cpu, Config);
	}

	[Test (Description = "ATtiny85: a PCIF set while PCIE is clear runs its vector as soon as GIMSK sets PCIE")]
	public void PendingPinChangeRunsWhenGimskSetsPcie ()
	{
		Cpu.WriteData (PCMSK, 0x01);
		portB.SetPinValue (0, true);
		PassCycles (HostLevelToPcif);
		Assert.That (Cpu.Mmio.Data[GIFR], Is.EqualTo (0x20));
		Cpu.WriteData (GIMSK, 0x20);
		Cpu.Mmio.Data[SREG] = 0x80;
		Cpu.Tick ();
		Assert.That (Cpu.Pc, Is.EqualTo (2));
	}

	[Test (Description = "ATtiny85: PUD is MCUCR bit 6, bit 4 is SM1 and leaves the pull-ups alone")]
	public void PullUpDisableIsBit6 ()
	{
		Cpu.WriteData (PORTB, 0x01);
		Cpu.WriteData (MCUCR, 1 << 4);
		Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.EqualTo (1));
		Cpu.WriteData (MCUCR, 1 << 6);
		Assert.That (Cpu.Mmio.Data[PINB] & 1, Is.EqualTo (0));
	}

	[Test (Description = "ATtiny85: with ADC1D set INT0 on PB2 sees no edge and PINB2 reads 0")]
	public void Adc1dDisablesInt0Input ()
	{
		Cpu.WriteData (MCUCR, 0x03);
		Cpu.WriteData (DIDR0, 1 << 2);
		portB.SetPinValue (2, true);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[PINB] & 4, Is.EqualTo (0));
			Assert.That (Cpu.Mmio.Data[GIFR], Is.EqualTo (0));
		});
	}
}
