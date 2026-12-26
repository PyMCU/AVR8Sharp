using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The rows of the compare output tables of the ATmega328P and the ATmega2560 that set a COM bit and still say "OCnx
/// disconnected", pinned with firmware on every timer and channel that has them, with the timer running:
/// <list type="bullet">
/// <item>OC0A and OC2A with COMnA1:0 = 01 and WGMn2 = 0 in fast PWM and phase correct PWM: "WGM02 = 0: Normal Port
/// Operation, OC0A Disconnected" (ATmega328P Tables 15-3, 15-4, 18-3, 18-4; ATmega2560 Tables 16-3, 16-4, 20-3, 20-4),
/// the register description's own rows. The override sentence beside them ("If one or both of the COM0A1:0 bits are set,
/// the OC0A output overrides") is followed by "When OC0A is connected to the pin", which admits a setting where it is
/// not.</item>
/// <item>OC1x (and OC3x, OC4x, OC5x on the ATmega2560) with COMnx1:0 = 01 in the PWM modes: "For all other WGM1 settings,
/// normal port operation, OC1A/OC1B disconnected" and "OC1B disconnected (normal port operation)" (ATmega328P Tables 16-2,
/// 16-3; ATmega2560 Tables 17-4, 17-5, which print OC1x for every OCnx), which 16.8 (17.8) names as the exceptions: "The
/// port override function is generally independent of the Waveform Generation mode, but there are some exceptions. Refer
/// to Table 16-1, Table 16-2 and Table 16-3 for details."</item>
/// </list>
/// In each case DDRxn and PORTxn are set and the pin stays high while the timer counts through its compare matches.
/// </summary>
[TestFixture]
public class MegaComRowsDisconnectedLeaveThePort
{
	internal static TimerConfig Config (bool mega, int n) => (mega, n) switch {
		(false, 0) => TimerPeripheral.Timer0Config,
		(false, 1) => TimerPeripheral.Timer1Config,
		(false, 2) => TimerPeripheral.Timer2Config,
		(true, 0) => TimerPeripheral.Mega2560Timer0Config,
		(true, 1) => TimerPeripheral.Mega2560Timer1Config,
		(true, 2) => TimerPeripheral.Mega2560Timer2Config,
		(true, 3) => TimerPeripheral.Mega2560Timer3Config,
		(true, 4) => TimerPeripheral.Mega2560Timer4Config,
		(true, 5) => TimerPeripheral.Mega2560Timer5Config,
		_ => throw new ArgumentException ("no such timer")
	};

	internal static string Sts (int address, int value) => $"        ldi r16, 0x{value:x2}\n        sts 0x{address:x3}, r16\n";

	internal static (ushort Port, byte Pin, ushort Ocr, byte Ocf, int Com0) Channel (TimerConfig c, char channel) => channel switch {
		'A' => (c.ComparatorPortA, c.ComparatorPinA, c.OCRA, c.OCFA, 0x40),
		'B' => (c.ComparatorPortB, c.ComparatorPinB, c.OCRB, c.OCFB, 0x10),
		_ => (c.ComparatorPortC, c.ComparatorPinC, c.OCRC, c.OCFC, 0x04)
	};

	// Runs the firmware to its hang loop and samples the pin after every instruction of the loop
	internal static (AvrCpu Cpu, List<PinState> Samples) Run (bool mega, TimerConfig c, ushort port, byte pin, string body, int steps)
	{
		var source = "        rjmp main\n.org 0x100\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 8192);
		var configs = mega
			? new[] { GpioPort.Mega2560PortAConfig, GpioPort.Mega2560PortBConfig, GpioPort.Mega2560PortCConfig, GpioPort.Mega2560PortDConfig,
			          GpioPort.Mega2560PortEConfig, GpioPort.Mega2560PortFConfig, GpioPort.Mega2560PortGConfig, GpioPort.Mega2560PortHConfig,
			          GpioPort.Mega2560PortJConfig, GpioPort.Mega2560PortKConfig, GpioPort.Mega2560PortLConfig }
			: new[] { GpioPort.PortBConfig, GpioPort.PortCConfig, GpioPort.PortDConfig };
		GpioPort? gpio = null;
		foreach (var config in configs) {
			var p = new GpioPort (cpu, config);
			if (config.PORT == port) gpio = p;
		}
		Assert.That (gpio, Is.Not.Null, "the pin's port");
		_ = new TimerPeripheral (cpu, c);
		var decoder = new NativeLutDecoder ();
		var samples = new List<PinState> ();
		// One instruction a step: the hang loop starts after the body's instructions
		var setup = body.Split ('\n').Count (l => l.Trim ().Length > 0) + 1;
		for (var i = 0; i < steps; i++) {
			decoder.Decode (cpu);
			cpu.Tick ();
			if (i >= setup) samples.Add (gpio!.GetPinState (pin));
		}
		return (cpu, samples);
	}

	[TestCase ("ATmega328P", 0, 1)]
	[TestCase ("ATmega328P", 0, 3)]
	[TestCase ("ATmega328P", 2, 1)]
	[TestCase ("ATmega328P", 2, 3)]
	[TestCase ("ATmega2560", 0, 1)]
	[TestCase ("ATmega2560", 0, 3)]
	[TestCase ("ATmega2560", 2, 1)]
	[TestCase ("ATmega2560", 2, 3)]
	[Description ("ATmega328P Tables 15-3/15-4 and 18-3/18-4 (ATmega2560 16-3/16-4 and 20-3/20-4), COMnA1:0 = 01: \"WGM02 = 0: " +
	              "Normal Port Operation, OC0A Disconnected\". With DDR and PORT set, OCnA's pin stays high in mode 1 and mode 3 " +
	              "while the timer runs at clk/1 through its matches at OCRnA = 10")]
	public void ComnA01WithoutWgmn2LeavesOcnaToThePort (string chip, int n, int mode)
	{
		var mega = chip == "ATmega2560";
		var c = Config (mega, n);
		var (port, pin, ocr, ocf, com0) = Channel (c, 'A');
		var body = Sts (port - 1, 1 << pin) + Sts (port, 1 << pin) + Sts (ocr, 10) + Sts (c.TCCRA, com0 | mode) + Sts (c.TCCRB, 0x01);
		var (cpu, samples) = Run (mega, c, port, pin, body, 1500);
		Assert.Multiple (() => {
			Assert.That (samples, Has.Count.GreaterThan (500), "samples over two periods and more");
			Assert.That (samples, Is.All.EqualTo (PinState.High), "the pin keeps PORTxn");
			Assert.That (cpu.Mmio.Data[c.TIFR] & ocf, Is.EqualTo (ocf), "the matches came");
		});
	}

	private static readonly int[] ModesWithoutToggleOfA = [1, 2, 3, 5, 6, 7, 8, 10];
	private static readonly int[] PwmModes = [1, 2, 3, 5, 6, 7, 8, 9, 10, 11, 14, 15];

	[TestCase ("ATmega328P", 1, 'A')]
	[TestCase ("ATmega328P", 1, 'B')]
	[TestCase ("ATmega2560", 1, 'A')]
	[TestCase ("ATmega2560", 1, 'B')]
	[TestCase ("ATmega2560", 1, 'C')]
	[TestCase ("ATmega2560", 3, 'A')]
	[TestCase ("ATmega2560", 3, 'B')]
	[TestCase ("ATmega2560", 3, 'C')]
	[TestCase ("ATmega2560", 4, 'A')]
	[TestCase ("ATmega2560", 4, 'B')]
	[TestCase ("ATmega2560", 4, 'C')]
	[TestCase ("ATmega2560", 5, 'A')]
	[TestCase ("ATmega2560", 5, 'B')]
	[TestCase ("ATmega2560", 5, 'C')]
	[Description ("ATmega328P Tables 16-2/16-3 (ATmega2560 17-4/17-5), COMnx1:0 = 01: \"WGM13:0 = 14 or 15 [9 or 11]: Toggle OC1A on " +
	              "Compare Match, OC1B [and OC1C] disconnected (normal port operation). For all other WGM1 settings, normal port " +
	              "operation, OC1A/OC1B disconnected\", and 16.8 (17.8): \"generally independent of the Waveform Generation mode, " +
	              "but there are some exceptions. Refer to Table 16-1, Table 16-2 and Table 16-3\". With DDR and PORT set, the pin " +
	              "stays high in every PWM mode (OCnA: those without its toggle) while the timer runs at clk/1, OCRnx = 10, TOP 99 " +
	              "where ICRn or OCRnA is TOP")]
	public void Comnx01InThePwmModesLeavesOcnxToThePort (string chip, int n, char channel)
	{
		var mega = chip == "ATmega2560";
		var c = Config (mega, n);
		var (port, pin, ocr, ocf, com0) = Channel (c, channel);
		Assert.That (ocr, Is.Not.Zero, "the channel exists");
		foreach (var mode in channel == 'A' ? ModesWithoutToggleOfA : PwmModes) {
			var body = Sts (port - 1, 1 << pin) + Sts (port, 1 << pin) +
			           (channel == 'A' ? "" : Sts (c.OCRA + 1, 0) + Sts (c.OCRA, 99)) + Sts (ocr + 1, 0) + Sts (ocr, 10) +
			           Sts (c.TCCRA, com0 | mode & 3) + Sts (c.TCCRB, (mode & 0xc) << 1) +
			           Sts (c.ICR + 1, 0) + Sts (c.ICR, 99) + Sts (c.TCCRB, (mode & 0xc) << 1 | 0x01);
			var (cpu, samples) = Run (mega, c, port, pin, body, 1500);
			Assert.Multiple (() => {
				Assert.That (samples, Has.Count.GreaterThan (500), $"mode {mode}: samples over several periods");
				Assert.That (samples, Is.All.EqualTo (PinState.High), $"mode {mode}: the pin keeps PORTxn");
				Assert.That (cpu.Mmio.Data[c.TIFR] & ocf, Is.EqualTo (ocf), $"mode {mode}: the matches came");
			});
		}
	}
}
