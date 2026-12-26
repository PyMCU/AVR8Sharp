namespace AVR8Sharp.Core.Peripherals;

/// <summary>
/// The power reduction register. "The Power Reduction Register, PRR, provides a method to stop the clock
/// to individual peripherals to reduce power consumption. The current state of the peripheral is frozen"
/// (datasheet, Power Reduction Register). Each bit stops the clock of one peripheral, which then stands
/// still, raises no flag and wakes nothing, until the bit is cleared. "... and the I/O registers can not
/// be read or written": each peripheral looks at <see cref="ClockGate.PowerReduced"/> in its register
/// hooks and, while it is set, takes no write and lets a read change nothing.
/// </summary>
public sealed class PowerReductionPeripheral
{
    // Data addresses and bit layouts from the avr-libc headers
    /// <summary>ATmega328P PRR, and PRR0 of the ATmega2560: PRADC, PRUSART0, PRSPI, PRTIM1, -, PRTIM0, PRTIM2, PRTWI.</summary>
    public const ushort MegaPrr = 0x64;
    /// <summary>ATmega2560 PRR1: PRUSART1, PRUSART2, PRUSART3, PRTIM3, PRTIM4, PRTIM5.</summary>
    public const ushort Mega2560Prr1 = 0x65;
    /// <summary>ATtiny25/45/85 PRR: PRADC, PRUSI, PRTIM0, PRTIM1.</summary>
    public const ushort Attiny85Prr = 0x40;
    /// <summary>ATtiny24/44/84 PRR: PRADC, PRUSI, PRTIM0, PRTIM1.</summary>
    public const ushort AttinyX4Prr = 0x20;
    /// <summary>ATtiny13A PRR: PRADC, PRTIM0.</summary>
    public const ushort Attiny13Prr = 0x45;

    /// <param name="cpu">The CPU.</param>
    /// <param name="register">Data address of the register.</param>
    /// <param name="clocks">The clock each bit stops, from bit 0 up; null for a bit that is reserved or has no model.</param>
    public PowerReductionPeripheral(Cpu cpu, ushort register, params ClockGate?[] clocks)
    {
        if (clocks.Length > 8) throw new ArgumentException("A register has eight bits.", nameof(clocks));
        cpu.Mmio.RegisterWrite(register, (value, oldValue, address, mask) =>
        {
            var newValue = (byte)((oldValue & ~mask) | (value & mask));
            cpu.Mmio.Data[address] = newValue;
            for (var bit = 0; bit < clocks.Length; bit++)
            {
                var clock = clocks[bit];
                if (clock != null) clock.PowerReduced = (newValue & (1 << bit)) != 0;
            }
            return true;
        });
    }
}
