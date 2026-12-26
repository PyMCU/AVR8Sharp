namespace AVR8Sharp.Core;

public static class Interrupt
{
	[Obsolete ("Process-global; use Cpu.OnInterruptDispatch, which is per instance.")]
	public static Action<int, uint>? OnInterruptDispatch { get; set; }

	/// <summary>
	/// Called when a BREAK instruction (0x9598) is executed.
	/// The parameter is the word address of the BREAK instruction.
	/// </summary>
	[Obsolete ("Process-global; use Cpu.OnBreakpoint, which is per instance.")]
	public static Action<uint>? OnBreakpoint { get; set; }

	/// <summary>
	/// Called when a SLEEP instruction (0x9588) is executed with the sleep enable bit set (without it SLEEP
	/// does nothing). The parameter is the sleep mode bits of the chip's sleep register: SM2:0 of SMCR
	/// (bits 3:1) on the megas, SM1:0 of MCUCR (bits 4:3) on the ATtinies.
	/// The host simulation can pause the CPU loop in response.
	/// </summary>
	[Obsolete ("Process-global; use Cpu.OnSleep, which is per instance.")]
	public static Action<byte>? OnSleep { get; set; }

	public static unsafe void DoInterrupt (Cpu cpu, int address)
	{
		cpu.RaiseInterruptDispatch (address, cpu.Pc);
		var sp = cpu.GetReg16(93);
		if (sp - (cpu.Pc22Bits ? 2 : 1) < cpu.StackLowLimit)
			throw new AvrStackOverflowException(cpu.Pc, sp - (cpu.Pc22Bits ? 2 : 1), cpu.StackLowLimit);
		if (sp < cpu._stackLimit)
		{
			cpu._data[sp] = (byte)(cpu.Pc & 0xff);
			cpu._ram[sp - 1] = (byte)(cpu.Pc >> 8 & 0xff);
			if (cpu.Pc22Bits)
			{
				cpu._ram[sp - 2] = (byte)(cpu.Pc >> 16 & 0xff);
			}
		}
		else cpu.PushBeyondData (sp, cpu.Pc, cpu.Pc22Bits ? 3 : 2, 2);
		cpu.SetReg16(93, (ushort)(sp - (cpu.Pc22Bits ? 3 : 2)));
		cpu._data[95] &= 0x7f;
		// Interrupt response is 4 cycles with a 16-bit PC and 5 with a 22-bit PC (3-byte push): the five chips with
		// a preset. (The ATmega640 and 1280, which share the ATmega2560's datasheet and have a 16-bit PC, are given
		// "five clock cycles minimum" there: a preset for them would need its own count.)
		// The interrupted instruction already charged its own cycles before Tick got here.
		cpu.Cycles += cpu.Pc22Bits ? 5UL : 4UL;
		cpu.Pc = (uint)address + cpu._vectorBase;
	}
}
