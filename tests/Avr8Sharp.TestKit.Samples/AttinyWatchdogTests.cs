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

    [Test(Description = "ATtiny25/45/85 8.4.1.2, safety level 2: \"the Watchdog Timer is always enabled, and the WDE bit will always " +
                        "read as one\"; Table 8-2: WDE = 1 with WDIE = 1 is \"Interrupt\" on time-out; 8.5.2: \"If WDE is set, WDIE is " +
                        "automatically cleared by hardware when a time-out occurs\". Nothing locks WDIE when WDTON is programmed (the " +
                        "fuse's note 5 sends to WDTCR, which says nothing of it): the first time-out interrupts, the next one resets")]
    public void Attiny85WdtonLeavesWdieFree()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.Pc = 0x20;
        tiny.SelfProgramming.HighFuse = 0xcf;   // WDTON programmed
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCR, WDE | WDIE);
        var written = cpu.ReadData(WDTCR);
        cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, WDIE);              // the timed sequence cannot clear WDE at level 2
        var afterClear = cpu.ReadData(WDTCR);
        Advance(cpu, Timeout16Ms);
        var first = (cpu.ReadData(WDTCR), cpu.ReadData(MCUSR) & 0x08);
        Advance(cpu, Timeout16Ms);
        Assert.Multiple(() =>
        {
            Assert.That(written & (WDE | WDIE), Is.EqualTo(WDE | WDIE), "WDIE can be set");
            Assert.That(afterClear & (WDE | WDIE), Is.EqualTo(WDE | WDIE), "WDE stays one");
            Assert.That(first.Item1 & (WDIF | WDIE), Is.EqualTo(WDIF), "first time-out: the interrupt flag, WDIE cleared");
            Assert.That(first.Item2, Is.Zero, "no reset at the first time-out");
            Assert.That(cpu.ReadData(MCUSR) & 0x08, Is.EqualTo(0x08), "the next one resets");
        });
    }

    [Test(Description = "ATtiny24/44/84 Table 19-4, note 4: \"Programming this fuse will disable the Watchdog Timer Interrupt\": with " +
                        "WDTON programmed WDIE stays zero and the time-out resets")]
    public void Attiny84WdtonLocksWdie()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.Pc = 0x20;
        tiny.SelfProgramming.HighFuse = 0xcf;   // WDTON programmed
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCR, WDE | WDIE);
        var written = cpu.ReadData(WDTCR);
        Advance(cpu, Timeout16Ms);
        Assert.Multiple(() =>
        {
            Assert.That(written & (WDE | WDIE), Is.EqualTo(WDE));
            Assert.That(cpu.ReadData(MCUSR) & 0x08, Is.EqualTo(0x08), "the first time-out resets");
        });
    }

    [Test(Description = "ATtiny13A 8.4: \"With the fuse programmed the System Reset mode bit (WDE) and Interrupt mode bit (WDTIE) are " +
                        "locked to 1 and 0 respectively\" (and Table 17-4, note 2: \"Programming this fuse will disable the Watchdog " +
                        "Timer Interrupt\")")]
    public void Attiny13WdtonLocksWdtie()
    {
        var tiny = new ATtiny13Simulation();
        var cpu = tiny.Cpu;
        cpu.Pc = 0x20;
        tiny.SelfProgramming.LowFuse = 0x5a;    // the preset's 0x7A with WDTON (bit 5) programmed
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCR, WDE | WDIE);
        var written = cpu.ReadData(WDTCR);
        Advance(cpu, 153_600);   // 16 ms at 9.6 MHz
        Assert.Multiple(() =>
        {
            Assert.That(written & (WDE | WDIE), Is.EqualTo(WDE));
            Assert.That(cpu.ReadData(MCUSR) & 0x08, Is.EqualTo(0x08), "the first time-out resets");
        });
    }

    // Table 8-1 of the ATtiny25/45/85 and ATtiny24/44/84, "WDT Configuration as a Function of the Fuse Settings of WDTON":
    // unprogrammed, safety level 1, "How to Disable the WDT: Timed sequence", "How to Change Time-out: No limitations";
    // programmed, safety level 2, "Always enabled", "Timed sequence"

    [TestCase("85"), TestCase("84")]
    [Description("Table 8-1, safety level 1: the time-out changes with \"No limitations\": WDTCR = WDIE | WDP2 | WDP1, the usual idiom " +
                 "for an interrupt every second, gives its first interrupt at 128K cycles of the oscillator (1 s), not at 16 ms")]
    public void TimeoutIdiomWithoutTheSequenceGivesOneSecond(string chip)
    {
        var cpu = Make(chip);
        cpu.Pc = 0x20;
        cpu.WriteData(WDTCR, WDIE | 0x06);
        const int oneSecond = 64 * Timeout16Ms;
        Advance(cpu, Timeout16Ms);
        var at16 = cpu.ReadData(WDTCR) & WDIF;
        Advance(cpu, oneSecond - Timeout16Ms - 1);
        var before = cpu.ReadData(WDTCR) & WDIF;
        Advance(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(cpu.ReadData(WDTCR) & 0x27, Is.EqualTo(0x06), "the prescaler was taken");
            Assert.That(at16, Is.Zero, "no interrupt at 16 ms");
            Assert.That(before, Is.Zero);
            Assert.That(cpu.ReadData(WDTCR) & WDIF, Is.EqualTo(WDIF), "the first interrupt at 1 s");
        });
    }

    [TestCase("85", false), TestCase("85", true), TestCase("84", false), TestCase("84", true)]
    [Description("Table 8-1, safety level 1: WDP changed on a running watchdog, with or without WDCE, moves the time-out to the new " +
                 "prescaler from where the count started")]
    public void PrescalerChangedWhileRunning(string chip, bool withWdce)
    {
        var cpu = Make(chip);
        cpu.Pc = 0x20;
        cpu.WriteData(WDTCR, WDIE);              // 16 ms
        Advance(cpu, Timeout16Ms / 2);
        if (withWdce) cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, WDIE | 0x01);       // 32 ms from the start
        Advance(cpu, 2 * Timeout16Ms - Timeout16Ms / 2 - 1);
        var before = cpu.ReadData(WDTCR) & WDIF;
        Advance(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero);
            Assert.That(cpu.ReadData(WDTCR) & WDIF, Is.EqualTo(WDIF), "32 ms after the start");
        });
    }

    [TestCase("85"), TestCase("84")]
    [Description("Table 8-1, safety level 1, \"How to Disable the WDT: Timed sequence\"; 8.4.1.1: \"A timed sequence is needed when " +
                 "disabling an enabled Watchdog Timer\": WDE written zero without it stays one")]
    public void ClearingWdeStillNeedsTheSequence(string chip)
    {
        var cpu = Make(chip);
        cpu.WriteData(WDTCR, WDE);
        cpu.WriteData(WDTCR, 0x01);
        var plain = cpu.ReadData(WDTCR);
        cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, 0x00);
        Assert.Multiple(() =>
        {
            Assert.That(plain & (WDE | 0x27), Is.EqualTo(WDE | 0x01), "WDE stays, the prescaler is taken");
            Assert.That(cpu.ReadData(WDTCR) & WDE, Is.Zero, "cleared within the sequence");
        });
    }

    [TestCase("85"), TestCase("84")]
    [Description("Table 8-1, WDTON programmed, safety level 2, \"How to Change Time-out: Timed sequence\"; 8.4.1.2: \"A timed sequence " +
                 "is needed when changing the Watchdog Time-out period\"")]
    public void WithWdtonTheTimeoutNeedsTheSequence(string chip)
    {
        var sim = chip == "85" ? (AvrTestSimulation)new ATtiny85Simulation() : ATtinyX4Simulation.ATtiny84();
        if (sim is ATtiny85Simulation t85) t85.SelfProgramming.HighFuse = 0xcf;
        else ((ATtinyX4Simulation)sim).SelfProgramming.HighFuse = 0xcf;
        var cpu = sim.Cpu;
        cpu.WriteData(WDTCR, WDE | 0x06);
        var plain = cpu.ReadData(WDTCR);
        cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, 0x06);
        Assert.Multiple(() =>
        {
            Assert.That(plain & (WDE | 0x27), Is.EqualTo(WDE), "refused without the sequence");
            Assert.That(cpu.ReadData(WDTCR) & (WDE | 0x27), Is.EqualTo(WDE | 0x06), "taken within it, WDE still one");
        });
    }

    [Test(Description = "ATtiny13A 8.4: \"alterations to the Watchdog set-up must follow timed sequences. The sequence for clearing WDE " +
                        "and changing time-out configuration is as follows\", whatever the fuse: WDP written without it is refused")]
    public void Attiny13TimeoutNeedsTheSequence()
    {
        var cpu = new ATtiny13Simulation().Cpu;
        cpu.WriteData(WDTCR, WDIE | 0x06);
        var plain = cpu.ReadData(WDTCR);
        cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, WDIE | 0x06);
        Assert.Multiple(() =>
        {
            Assert.That(plain & 0x27, Is.Zero, "refused without the sequence");
            Assert.That(cpu.ReadData(WDTCR) & 0x27, Is.EqualTo(0x06), "taken within it");
        });
    }
}
