using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// USIDR (ATtiny25/45/85 15.5.1, ATtiny24/44/84 14.5.1): "If a serial clock occurs at the same cycle the register
/// is written, the register will contain the value written and no shift is performed." A write lands at the end
/// of its instruction, as the port dates it: OUT in its only cycle, STS in its second.
/// </summary>
[TestFixture]
public class UsiUsidrWrite : AvrTestBase
{
	const int USICR = 0x2d;
	const int USIDR = 0x2f;
	const int PINB = 0x36;
	const int DDRB = 0x37;
	const int PORTB = 0x38;
	const int USICS0 = 1 << 2;
	const int USICS1 = 1 << 3;
	const int USICLK = 1 << 1;
	const int USITC = 1 << 0;
	const int USIWM0 = 1 << 4;
	const byte DI = 0;
	const byte DO = 1;
	const byte USCK = 2;

	// ATmega328P Timer0 registers, clear of the ATtiny85 USI and port B addresses used here
	const int TCCR0A = 0x44;
	const int TCCR0B = 0x45;
	const int OCR0A = 0x47;

	private GpioPort _portB = null!;

	protected override void SetupPeripherals ()
	{
		_portB = new GpioPort (Cpu, new GpioPortConfig (pin: PINB, ddr: DDRB, port: PORTB));
	}

	private void Run (string body, int instructions)
	{
		var program = new AsmProgram (body).Compile ();
		Cpu.LoadProgram (program.Program);
		new TestProgramRunner (Cpu, _ => { }).RunInstructions (instructions);
	}

	// LDI, LDI, OUT USICR, then the write of 0xA5 to USIDR from cycle 3
	private const string ExternalClock = @"
        LDI r16, 0x08   ; USICS1: external clock, positive edge
        LDI r17, 0xa5
        OUT 0x0d, r16
";

	[TestCase (3UL, 0xa5, Description = "an edge before the write: the write replaces the shifted value")]
	[TestCase (4UL, 0xa5, Description = "the edge that ends the cycle of OUT: no shift")]
	[TestCase (5UL, 0x4a, Description = "the next edge shifts the value written")]
	public void Out_And_An_External_Edge (ulong edge, int usidr)
	{
		_ = new UsiPeripheral (Cpu, UsiPeripheral.Attiny85UsiConfig);
		_portB.SetPinValue (DI, false);
		_portB.SetPinValue (USCK, false);
		_portB.SetPinValue (USCK, true, edge);
		Run (ExternalClock + "        OUT 0x0f, r17\n        NOP\n        NOP\n        NOP\n", 7);
		Assert.That (Cpu.Mmio.Data[USIDR], Is.EqualTo (usidr));
	}

	[TestCase (4UL, 0xa5, Description = "an edge in the first cycle of STS comes before the write lands")]
	[TestCase (5UL, 0xa5, Description = "the edge that ends the second cycle of STS, where it writes: no shift")]
	[TestCase (6UL, 0x4a)]
	public void Sts_And_An_External_Edge (ulong edge, int usidr)
	{
		_ = new UsiPeripheral (Cpu, UsiPeripheral.Attiny85UsiConfig);
		_portB.SetPinValue (DI, false);
		_portB.SetPinValue (USCK, false);
		_portB.SetPinValue (USCK, true, edge);
		Run (ExternalClock + "        STS 0x2f, r17\n        NOP\n        NOP\n        NOP\n", 7);
		Assert.That (Cpu.Mmio.Data[USIDR], Is.EqualTo (usidr));
	}

	[Test (Description = "A host edge between two instructions, just after OUT USIDR, falls on the edge the write lands on")]
	public void Host_Edge_Right_After_The_Write ()
	{
		_ = new UsiPeripheral (Cpu, UsiPeripheral.Attiny85UsiConfig);
		_portB.SetPinValue (DI, false);
		_portB.SetPinValue (USCK, false);
		Run (ExternalClock + "        OUT 0x0f, r17\n        NOP\n", 4);
		Assert.That (Cpu.Cycles, Is.EqualTo (4));
		_portB.SetPinValue (USCK, true);
		Assert.That (Cpu.Mmio.Data[USIDR], Is.EqualTo (0xa5));
	}

	[Test (Description = "Edges the chip makes itself come from another instruction: OUT USIDR then OUT PORTB toggling USCK shifts")]
	public void Firmware_Edge_Right_After_The_Write_Shifts ()
	{
		_ = new UsiPeripheral (Cpu, UsiPeripheral.Attiny85UsiConfig);
		_portB.SetPinValue (DI, false);
		Run (@"
        LDI r18, 0x04   ; USCK as an output
        OUT 0x17, r18
        LDI r16, 0x08
        LDI r17, 0xa5
        OUT 0x0d, r16
        OUT 0x0f, r17
        OUT 0x18, r18   ; USCK high
", 7);
		Assert.That (Cpu.Mmio.Data[USIDR], Is.EqualTo (0x4a));
	}

	[Test (Description = "A USITC strobe right after OUT USIDR is a write of USICR, another instruction: it shifts")]
	public void Usitc_Right_After_The_Write_Shifts ()
	{
		_ = new UsiPeripheral (Cpu, UsiPeripheral.Attiny85UsiConfig);
		_portB.SetPinValue (DI, false);
		Run (@"
        LDI r18, 0x04
        OUT 0x17, r18
        LDI r16, 0x18   ; three-wire, USICS1
        LDI r19, 0x19   ; and USITC
        LDI r17, 0xa5
        OUT 0x0d, r16
        OUT 0x0f, r17
        OUT 0x0d, r19
", 8);
		Assert.That (Cpu.Mmio.Data[USIDR], Is.EqualTo (0x4a));
	}

	[TestCase (9, 0xa5, Description = "USICS = 01: the compare match at 11 falls on the edge OUT USIDR at 10 lands on: no shift")]
	[TestCase (8, 0x4a, Description = "USICS = 01: OUT USIDR at 9 lands at 10; the compare match at 11 shifts")]
	[TestCase (10, 0xa5, Description = "USICS = 01: OUT USIDR at 11 comes after the compare match")]
	public void Timer0_Compare_Match_And_Out (int nops, int usidr)
	{
		var timer0 = new TimerPeripheral (Cpu, TimerPeripheral.Timer0Config);
		_ = new UsiPeripheral (Cpu, new UsiConfig (USICR, 0x2e, USIDR, 0x30, 0x0d, 0x0e,
			port: PORTB, dataInputPin: DI, dataOutputPin: DO, clockPin: USCK), timer0);
		var matches = new List<ulong> ();
		timer0.OnTimerEvent += e => { if (e == TimerEvent.CompareA) matches.Add (Cpu.EventCycle); };
		_portB.SetPinValue (DI, false);
		Cpu.WriteData (USICR, USICS0);
		Cpu.WriteData (OCR0A, 9);
		Cpu.WriteData (TCCR0A, 2); // CTC: matches at 11, 21, ...
		Cpu.WriteData (TCCR0B, 1);
		Run ("        LDI r17, 0xa5\n" + string.Concat (Enumerable.Repeat ("        NOP\n", nops)) + "        OUT 0x0f, r17\n        NOP\n        NOP\n        NOP\n", nops + 5);
		Assert.Multiple (() => {
			Assert.That (matches, Is.EqualTo (new[] { 11UL }));
			Assert.That (Cpu.Mmio.Data[USIDR], Is.EqualTo (usidr));
		});
	}
}
