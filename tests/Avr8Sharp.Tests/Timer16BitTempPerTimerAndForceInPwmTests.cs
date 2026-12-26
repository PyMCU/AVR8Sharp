using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Two statements of the 16-bit timer chapters that the ledger pinned only on another timer or another chip: each
/// 16-bit timer of the ATmega2560 has its own TEMP (17.3), and FOC1A of the ATmega328P's Timer/Counter1 does nothing in
/// the PWM modes (16.11.3). Firmware, by STS and LDS.
/// </summary>
[TestFixture]
public class Timer16BitTempPerTimerAndForceInPwm
{
	private static byte[] Run (string body, bool mega)
	{
		var source = "        rjmp main\n.org 0x100\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 8192);
		if (mega) {
			_ = new GpioPort (cpu, GpioPort.Mega2560PortBConfig);
			_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer1Config);
			_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer3Config);
			_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer4Config);
			_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer5Config);
		} else {
			_ = new GpioPort (cpu, GpioPort.PortBConfig);
			_ = new TimerPeripheral (cpu, TimerPeripheral.Timer1Config);
		}
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 200; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20..28];
	}

	[TestCase (0x84, 0x94)]
	[TestCase (0x94, 0xa4)]
	[TestCase (0xa4, 0x124)]
	[TestCase (0x124, 0x84)]
	[Description ("ATmega2560 17.3: \"Each 16-bit timer has a single 8-bit register for temporary storing of the high byte of the " +
	              "16-bit access. The same Temporary Register is shared between all 16-bit registers within each 16-bit timer\": " +
	              "within each, so a high byte written to another timer between TCNTnH and TCNTnL leaves this one's TEMP. TCNTnH = " +
	              "0x12, then TCNTmH = 0x34 of another timer, then TCNTnL = 0x56: TCNTn reads 0x1256 (both timers stopped)")]
	public void EachSixteenBitTimerHasItsOwnTemp (int tcnt, int other)
	{
		var r = Run ($"        ldi r16, 0x12\n        sts 0x{tcnt + 1:x3}, r16\n        ldi r16, 0x34\n        sts 0x{other + 1:x3}, r16\n" +
		             $"        ldi r16, 0x56\n        sts 0x{tcnt:x3}, r16\n        lds r20, 0x{tcnt:x3}\n        lds r21, 0x{tcnt + 1:x3}\n", true);
		Assert.That (r[0] | r[1] << 8, Is.EqualTo (0x1256));
	}

	[TestCase (5)]
	[TestCase (8)]
	[TestCase (10)]
	[TestCase (14)]
	[TestCase (15)]
	[Description ("ATmega328P 16.11.3: \"The FOC1A/FOC1B bits are only active when the WGM13:0 bits specifies a non-PWM mode\": " +
	              "with COM1A1:0 = 3 and the timer stopped in a PWM mode, FOC1A written by STS leaves OC1A at 0 (PINB1 read 0), while " +
	              "the same write in normal mode sets it")]
	public void Foc1aDoesNothingInThePwmModes (int mode)
	{
		string Program (int m) =>
			"        ldi r16, 2\n        out 0x04, r16\n" +
			$"        ldi r16, 0x{0xc0 | m & 3:x2}\n        sts 0x80, r16\n        ldi r16, 0x{(m & 0xc) << 1:x2}\n        sts 0x81, r16\n" +
			"        ldi r16, 0x80\n        sts 0x82, r16\n        nop\n        in r20, 0x03\n";
		var pwm = Run (Program (mode), false);
		var normal = Run (Program (0), false);
		Assert.Multiple (() => {
			Assert.That (pwm[0] & 2, Is.Zero, "PWM mode");
			Assert.That (normal[0] & 2, Is.EqualTo (2), "normal mode");
		});
	}
}
