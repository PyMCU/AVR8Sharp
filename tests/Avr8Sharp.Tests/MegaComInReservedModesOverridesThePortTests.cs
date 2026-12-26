using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.Tests;

/// <summary>
/// COM bits set while a timer is in one of its reserved waveform generation modes, ATmega328P and ATmega2560: modes 4
/// and 6 of Timer/Counter0 and Timer/Counter2 (Tables 15-8, 18-8; ATmega2560 16-8, 20-8) and mode 13 of the 16-bit
/// timers (Table 16-4; ATmega2560 17-2). The tables give these modes no row of their own, and the compare output tables
/// do not name them; the pin is decided by the override sentences, which do not depend on the mode:
/// <list type="bullet">
/// <item>8-bit (15.6, 18.6; ATmega2560 16.6, 20.6): "The general I/O port function is overridden by the Output Compare
/// (OC0x) from the Waveform Generator if either of the COM0x1:0 bits are set ... The port override function is
/// independent of the Waveform Generation mode", with Figure 15-4 (18-4), whose multiplexer is selected by COMnx1 OR
/// COMnx0 alone, and each register description: "If one or both of the COM0A1:0 bits are set, the OC0A output overrides
/// the normal port functionality of the I/O pin it is connected to".</item>
/// <item>16-bit (16.8; ATmega2560 17.8): "The port override function is generally independent of the Waveform
/// Generation mode, but there are some exceptions. Refer to Table 16-1, Table 16-2 and Table 16-3": the exceptions are
/// the COMnx1:0 = 01 rows of the PWM tables, and mode 13 is in none of those tables.</item>
/// </list>
/// So in a reserved mode a set COM bit gives the pin the OCnx register, not PORTxn. Each case is run both ways: OCnx = 0
/// (as after reset) with PORTxn = 1, and OCnx = 1 (set by FOCnx in normal mode with COMnx = 11) with PORTxn = 0; the timer
/// then counts at clk/1 in the reserved mode with COMnx = 01, 10 and 11 in turn, and the pin follows OCnx throughout.
/// </summary>
[TestFixture]
public class MegaComInReservedModesOverridesThePort
{
	private static string Sts (int address, int value) => MegaComRowsDisconnectedLeaveThePort.Sts (address, value);

	[TestCase ("ATmega328P", 0, 'A')]
	[TestCase ("ATmega328P", 0, 'B')]
	[TestCase ("ATmega328P", 1, 'A')]
	[TestCase ("ATmega328P", 1, 'B')]
	[TestCase ("ATmega328P", 2, 'A')]
	[TestCase ("ATmega328P", 2, 'B')]
	[TestCase ("ATmega2560", 0, 'A')]
	[TestCase ("ATmega2560", 0, 'B')]
	[TestCase ("ATmega2560", 1, 'A')]
	[TestCase ("ATmega2560", 1, 'B')]
	[TestCase ("ATmega2560", 1, 'C')]
	[TestCase ("ATmega2560", 2, 'A')]
	[TestCase ("ATmega2560", 2, 'B')]
	[TestCase ("ATmega2560", 3, 'A')]
	[TestCase ("ATmega2560", 3, 'B')]
	[TestCase ("ATmega2560", 3, 'C')]
	[TestCase ("ATmega2560", 4, 'A')]
	[TestCase ("ATmega2560", 4, 'B')]
	[TestCase ("ATmega2560", 4, 'C')]
	[TestCase ("ATmega2560", 5, 'A')]
	[TestCase ("ATmega2560", 5, 'B')]
	[TestCase ("ATmega2560", 5, 'C')]
	[Description ("ATmega328P 15.6/18.6 and 16.8 (ATmega2560 16.6/20.6 and 17.8): \"The general I/O port function is overridden by " +
	              "the Output Compare (OCnx) from the Waveform Generator if either of the COMnx1:0 bits are set ... The port override " +
	              "function is independent of the Waveform Generation mode\" (16-bit: \"generally independent ... exceptions. Refer " +
	              "to Table 16-1, Table 16-2 and Table 16-3\", which do not have mode 13). In the reserved modes (8-bit 4 and 6, " +
	              "16-bit 13), with COMnx = 01, 10 or 11, the pin shows OCnx (0 against PORTxn = 1, then 1 against PORTxn = 0) while " +
	              "the timer runs at clk/1")]
	public void ComInAReservedModeGivesThePinOcnx (string chip, int n, char channel)
	{
		var mega = chip == "ATmega2560";
		var c = MegaComRowsDisconnectedLeaveThePort.Config (mega, n);
		var (port, pin, ocr, _, com0) = MegaComRowsDisconnectedLeaveThePort.Channel (c, channel);
		Assert.That (ocr, Is.Not.Zero, "the channel exists");
		var wide = c.Bits == 16;
		var shift = channel switch { 'A' => 6, 'B' => 4, _ => 2 };
		var foc = channel switch { 'A' => 0x80, 'B' => 0x40, _ => 0x20 };
		foreach (var mode in wide ? new[] { 13 } : new[] { 4, 6 })
			foreach (var ocnx in new[] { false, true })
				foreach (var com in new[] { 1, 2, 3 }) {
					// OCnx set by FOCnx with COMnx = 11 in normal mode (FOCnx in TCCRnC of a 16-bit timer, TCCRnB of an 8-bit)
					var set = ocnx ? Sts (c.TCCRA, 3 << shift) + Sts (wide ? c.TCCRC : c.TCCRB, foc) + Sts (c.TCCRA, 0) : "";
					var wgmA = mode & 3;
					var wgmB = wide ? (mode & 0xc) << 1 : (mode & 4) << 1;
					var body = set + Sts (port - 1, 1 << pin) + Sts (port, ocnx ? 0 : 1 << pin) +
					           (wide ? Sts (ocr + 1, 0) : "") + Sts (ocr, 10) +
					           Sts (c.TCCRB, wgmB) + Sts (c.TCCRA, com << shift | wgmA) + Sts (c.TCCRB, wgmB | 0x01);
					var (cpu, samples) = MegaComRowsDisconnectedLeaveThePort.Run (mega, c, port, pin, body, 1500);
					var expected = ocnx ? PinState.High : PinState.Low;
					Assert.Multiple (() => {
						Assert.That (samples, Has.Count.GreaterThan (500), $"mode {mode}, COM {com}, OCnx {ocnx}: samples");
						Assert.That (samples, Is.All.EqualTo (expected), $"mode {mode}, COM {com}, OCnx {ocnx}: the pin shows OCnx, not PORTxn");
						Assert.That (cpu.Mmio.Data[c.TCCRA] & 3 << shift, Is.EqualTo (com << shift), "COMnx as written");
					});
				}
	}
}
