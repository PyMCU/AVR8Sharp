using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// OSCCAL on the ATtinies, which run from their calibrated RC oscillator: the frequency follows the typical
/// curve of each datasheet's figure "Calibrated Oscillator Frequency vs. OSCCAL Value", relative to the
/// frequency at the calibration byte.
/// </summary>
[TestFixture]
public class OscillatorCalibrationTests
{
	const int OSCCAL = 0x51;

	static (AvrCpu Cpu, ClockPeripheral Clock) Build (ClockConfig config, uint frequency = 8_000_000)
	{
		var cpu = new AvrCpu (new ushort[0x100], 512);
		return (cpu, new ClockPeripheral (cpu, frequency, config));
	}

	[Test (Description = "\"During reset, this byte is automatically written into the OSCCAL Register\": at the calibration value the oscillator is on its frequency")]
	public void AtTheCalibrationValueTheFrequencyIsNominal ()
	{
		var (cpu, clock) = Build (ClockPeripheral.Attiny85ClockConfig);
		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[OSCCAL], Is.EqualTo (0x80));
			Assert.That (clock.Frequency, Is.EqualTo (8_000_000));
		});
	}

	// ATtiny85, the figure's points in MHz: 128 -> 7.5, 160 -> 8.6, 255 -> 15.2, 96 -> 7.6, 127 -> 9.8, 0 -> 4.6
	[TestCase (160, 8.6 / 7.5)]
	[TestCase (255, 15.2 / 7.5)]
	[TestCase (96, 7.6 / 7.5)]
	[TestCase (0, 4.6 / 7.5)]
	[TestCase (127, 9.8 / 7.5, Description = "\"A setting of OSCCAL = 0x7F gives a higher frequency than OSCCAL = 0x80\"")]
	[TestCase (144, 1.070825, Description = "Half way between two points: the square root of their ratio")]
	public void OsccalMovesTheFrequencyAlongTheCurve (int osccal, double ratio)
	{
		var (cpu, clock) = Build (ClockPeripheral.Attiny85ClockConfig);
		var changes = new List<uint> ();
		clock.FrequencyChanged += changes.Add;

		cpu.WriteData (OSCCAL, (byte)osccal);

		Assert.Multiple (() => {
			Assert.That (clock.Frequency, Is.EqualTo (8_000_000 * ratio).Within (0.01).Percent);
			Assert.That (changes, Is.EqualTo (new[] { clock.Frequency }));
		});
	}

	[Test (Description = "The frequency is relative to the one at the factory calibration byte, which differs from chip to chip")]
	public void TheCalibrationByteIsTheReference ()
	{
		var (cpu, clock) = Build (ClockPeripheral.Attiny85ClockConfig);
		clock.OscillatorCalibration = 160;
		cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[OSCCAL], Is.EqualTo (160), "loaded at reset");
			Assert.That (clock.Frequency, Is.EqualTo (8_000_000));
		});

		cpu.WriteData (OSCCAL, 128);
		Assert.That (clock.Frequency, Is.EqualTo (8_000_000 * 7.5 / 8.6).Within (0.001).Percent);
	}

	[Test (Description = "ATtiny25/45/85 20.3.2 Calibration Bytes: \"In ATtiny15 compatibility mode the calibration data for 6.4 MHz operation is used instead\" (Table 20-6: the byte at address 0x03 of the signature row)")]
	public void Attiny15ModeLoadsThe64MHzCalibrationByte ()
	{
		var (cpu, clock) = Build (ClockPeripheral.Attiny85ClockConfig, 6_400_000);
		var spm = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Attiny85Config, 6_400_000);
		spm.SignatureRow[1] = 0x80;   // 8.0 MHz
		spm.SignatureRow[3] = 0x5a;   // 6.4 MHz
		spm.LowFuse = 0xe3;           // CKSEL = 0011
		cpu.Reset ();
		var attiny15 = (cpu.Mmio.Data[OSCCAL], clock.OscillatorCalibration, clock.Frequency);

		spm.LowFuse = 0xe2;           // the 8 MHz RC oscillator
		cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (attiny15, Is.EqualTo (((byte)0x5a, (byte)0x5a, 6_400_000u)), "OSCCAL, the calibration point, the frequency");
			Assert.That (cpu.Mmio.Data[OSCCAL], Is.EqualTo (0x80), "out of the mode, the 8 MHz byte");
			Assert.That (clock.OscillatorCalibration, Is.EqualTo (0x80));
		});
	}

	[Test (Description = "A reset brings OSCCAL, and the frequency, back, and says so: the time that has passed does not jump")]
	public void ResetRestoresTheCalibration ()
	{
		var (cpu, clock) = Build (ClockPeripheral.Attiny85ClockConfig);
		cpu.WriteData (OSCCAL, 255);
		Assert.That (clock.Frequency, Is.GreaterThan (16_000_000));
		cpu.Cycles = 800_000;
		var before = clock.TimeMillis;
		var changes = new List<uint> ();
		clock.FrequencyChanged += changes.Add;

		cpu.Reset ();

		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[OSCCAL], Is.EqualTo (0x80));
			Assert.That (clock.Frequency, Is.EqualTo (8_000_000));
			Assert.That (changes, Is.EqualTo (new uint[] { 8_000_000 }), "those who follow the clock hear of it");
			Assert.That (clock.TimeMillis, Is.EqualTo (before));
		});
	}

	[Test (Description = "On a crystal or an external clock OSCCAL is a register and nothing more")]
	public void OsccalDoesNothingWithoutTheInternalOscillator ()
	{
		var (cpu, clock) = Build (ClockPeripheral.Attiny85ClockConfig);
		clock.InternalOscillator = false;

		cpu.WriteData (OSCCAL, 200);

		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[OSCCAL], Is.EqualTo (200));
			Assert.That (clock.Frequency, Is.EqualTo (8_000_000));
		});
	}

	[Test (Description = "The prescaler divides the moved frequency")]
	public void ThePrescalerStillApplies ()
	{
		var (cpu, clock) = Build (ClockPeripheral.Attiny85ClockConfig);
		cpu.WriteData (OSCCAL, 160);
		cpu.WriteData (0x46, 0x80);   // CLKPCE
		cpu.WriteData (0x46, 0x01);   // divide by 2
		cpu.Cycles += 2; cpu.Tick (); // the new division is active from the end of the cycle after the write

		Assert.That (clock.Frequency, Is.EqualTo (4_000_000 * 8.6 / 7.5).Within (0.001).Percent);
	}

	[Test (Description = "ATtiny13A: OSCCAL has seven bits, one range, and its own curve around 9.6 MHz")]
	public void Attiny13HasSevenBits ()
	{
		var (cpu, clock) = Build (ClockPeripheral.Attiny13ClockConfig, 9_600_000);
		Assert.That (cpu.Mmio.Data[OSCCAL], Is.EqualTo (0x58), "the placeholder calibration byte has seven bits");

		cpu.WriteData (OSCCAL, 0xe0);   // bit 7 does not exist: 0x60, which the figure has at 10.4 MHz

		Assert.Multiple (() => {
			Assert.That (cpu.Mmio.Data[OSCCAL], Is.EqualTo (0x60));
			// 0x58 lies half way between 80 (8.6 MHz) and 96 (10.4 MHz)
			Assert.That (clock.Frequency, Is.EqualTo (9_600_000 * 10.4 / Math.Sqrt (8.6 * 10.4)).Within (0.001).Percent);
		});
	}

	[Test (Description = "The megas' configuration has no curve: their presets run from a crystal")]
	public void TheMegaConfigurationLeavesOsccalAlone ()
	{
		var (cpu, clock) = Build (ClockPeripheral.ClockConfig, 16_000_000);
		cpu.WriteData (0x66, 0xff);
		Assert.That (clock.Frequency, Is.EqualTo (16_000_000));
	}
}
