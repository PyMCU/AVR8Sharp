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

    [TestCase("85"), TestCase("84")]
    [Description("ATtiny25/45/85 and ATtiny24/44/84 8.4: \"The WDR - Watchdog Reset - instruction resets the Watchdog Timer. The " +
                 "Watchdog Timer is also reset when it is disabled and when a Chip Reset occurs.\" A write that leaves it enabled " +
                 "(setting WDIE, as 8.5.2 asks after each interrupt) does not restart the count")]
    public void WriteThatLeavesItEnabledDoesNotRestartTheCount(string chip)
    {
        var cpu = Make(chip);
        cpu.Pc = 0x20;
        cpu.WriteData(WDTCR, WDE);              // reset mode, 16 ms; setting WDE needs no timed sequence
        Advance(cpu, Timeout16Ms / 2);
        cpu.WriteData(WDTCR, WDE | WDIE);       // interrupt and reset mode
        Advance(cpu, Timeout16Ms / 2 - 1);
        var before = cpu.ReadData(WDTCR) & WDIF;
        Advance(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero);
            Assert.That(cpu.ReadData(WDTCR) & WDIF, Is.EqualTo(WDIF), "16 ms after the write that enabled it");
        });
    }

    [TestCase("85"), TestCase("84")]
    [Description("8.4: \"The Watchdog Timer is also reset when it is disabled\": enabled again, it counts from zero")]
    public void DisablingResetsTheCount(string chip)
    {
        var cpu = Make(chip);
        cpu.Pc = 0x20;
        cpu.WriteData(WDTCR, WDIE);             // interrupt mode, 16 ms
        Advance(cpu, Timeout16Ms / 2);
        cpu.WriteData(WDTCR, 0);                // stopped
        Advance(cpu, Timeout16Ms / 4);
        cpu.WriteData(WDTCR, WDIE);             // running again
        Advance(cpu, Timeout16Ms - 1);
        var before = cpu.ReadData(WDTCR) & WDIF;
        Advance(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero);
            Assert.That(cpu.ReadData(WDTCR) & WDIF, Is.EqualTo(WDIF), "16 ms after it was enabled again");
        });
    }
}
