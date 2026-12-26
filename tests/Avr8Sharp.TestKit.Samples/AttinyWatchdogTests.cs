using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>The watchdog of the ATtinies: WDTCR (ATtiny25/45/85, ATtiny13A) and WDTCSR (ATtiny24/44/84), all at 0x41.</summary>
[TestFixture]
public class AttinyWatchdogTests
{
    const ushort MCUSR = 0x54, WDTCR = 0x41;
    const byte WDIF = 0x80, WDIE = 0x40, WDCE = 0x10, WDE = 0x08;
    const int Timeout16Ms = 128_000;   // 2K cycles of the 128 kHz oscillator at 8 MHz

    static AVR8Sharp.Core.Cpu Make(string chip) => chip == "85" ? new ATtiny85Simulation().Cpu : ATtinyX4Simulation.ATtiny84().Cpu;

    static void Advance(AVR8Sharp.Core.Cpu cpu, int cycles)
    {
        cpu.Cycles += (ulong)cycles;
        cpu.Tick();
    }

    [TestCase("85", 9), TestCase("85", 10), TestCase("85", 15)]
    [TestCase("84", 9), TestCase("84", 10), TestCase("84", 15)]
    [Description("ATtiny25/45/85 and ATtiny24/44/84 8.5.2, Table 8-3, note 1: WDP3:0 = 1010 to 1111 are \"Reserved\", and \"If " +
                 "selected, one of the valid settings below 0b1010 will be used\": the longest, 1024K cycles (8 s), is taken, so the " +
                 "watchdog in system reset mode resets the chip by then and not before (9 is the control)")]
    public void ReservedPrescalerUsesTheLongestValidSetting(string chip, int wdp)
    {
        var cpu = Make(chip);
        cpu.Pc = 0x20;
        cpu.WriteData(MCUSR, 0);
        var bits = (byte)(WDE | ((wdp & 8) << 2) | (wdp & 7));
        cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, bits);
        const int period = 512 * Timeout16Ms;   // 1024K cycles of the oscillator
        Advance(cpu, period - 1);
        var before = cpu.ReadData(MCUSR) & 0x08;
        Advance(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero, "no reset before 1024K oscillator cycles");
            Assert.That(cpu.ReadData(MCUSR) & 0x08, Is.EqualTo(0x08), "WDRF at 1024K oscillator cycles");
        });
    }
}
