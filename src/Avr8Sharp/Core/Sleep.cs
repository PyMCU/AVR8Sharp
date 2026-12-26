namespace AVR8Sharp.Core;

/// <summary>The sleep modes of the classic AVR parts (datasheet, "Power Management and Sleep Modes").</summary>
public enum SleepMode : byte
{
	/// <summary>The CPU stops; every peripheral keeps running.</summary>
	Idle,
	/// <summary>The CPU and the I/O clock stop; the ADC, the asynchronous timer and the watchdog run.</summary>
	AdcNoiseReduction,
	/// <summary>Every clock stops and so does the oscillator; only the watchdog runs.</summary>
	PowerDown,
	/// <summary>As power-down, with the asynchronous timer still running.</summary>
	PowerSave,
	/// <summary>As power-down, with the oscillator kept running for a quick wake-up.</summary>
	Standby,
	/// <summary>As power-save, with the oscillator kept running for a quick wake-up.</summary>
	ExtendedStandby,
}

/// <summary>Where a chip keeps its sleep enable bit and its sleep mode bits, and what each mode value selects.</summary>
public sealed class SleepConfig
{
	/// <summary>ATmega328P, ATmega2560 and their families: SMCR at 0x53, SE in bit 0, SM2:0 in bits 3:1.</summary>
	public static readonly SleepConfig Smcr = new (0x53, 0x01, 1, [
		SleepMode.Idle, SleepMode.AdcNoiseReduction, SleepMode.PowerDown, SleepMode.PowerSave,
		null, null, SleepMode.Standby, SleepMode.ExtendedStandby,
	]);

	/// <summary>ATtiny13 and ATtiny25/45/85: MCUCR at 0x55, SE in bit 5, SM1:0 in bits 4:3.</summary>
	public static readonly SleepConfig McucrTiny = new (0x55, 0x20, 3, [
		SleepMode.Idle, SleepMode.AdcNoiseReduction, SleepMode.PowerDown, null,
	]);

	/// <summary>ATtiny24/44/84: the same register and bits, with SM1:0 = 11 selecting standby.</summary>
	public static readonly SleepConfig McucrTinyX4 = new (0x55, 0x20, 3, [
		SleepMode.Idle, SleepMode.AdcNoiseReduction, SleepMode.PowerDown, SleepMode.Standby,
	]);

	/// <param name="register">Data address of the register, below 0x100.</param>
	/// <param name="enableMask">The SE bit.</param>
	/// <param name="modeShift">Position of the lowest sleep mode bit.</param>
	/// <param name="modes">The mode each value of the mode bits selects; null for a reserved value. A power of two long.</param>
	public SleepConfig (ushort register, byte enableMask, byte modeShift, SleepMode?[] modes)
	{
		ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual (register, 0x100);
		if (modes.Length == 0 || (modes.Length & (modes.Length - 1)) != 0)
			throw new ArgumentException ("The mode table needs one entry per value of the mode bits.", nameof (modes));
		Register = register;
		EnableMask = enableMask;
		ModeShift = modeShift;
		Modes = modes;
	}

	public ushort Register { get; }
	public byte EnableMask { get; }
	public byte ModeShift { get; }
	public SleepMode?[] Modes { get; }
}
