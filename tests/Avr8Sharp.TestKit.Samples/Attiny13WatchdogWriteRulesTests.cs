using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) 8.4 and 8.5.2: what a write of WDTCR may change with and without the timed sequence, with the
/// WDTON fuse programmed and unprogrammed. The chapter has no safety levels: "To further ensure program security,
/// alterations to the Watchdog set-up must follow timed sequences. The sequence for clearing WDE and changing time-out
/// configuration is as follows", and WDCE: "To clear the WDE bit, and/or change the prescaler bits, WDCE must be set."
/// </summary>
[TestFixture]
public class Attiny13WatchdogWriteRulesTests
{
    const ushort WDTCR = 0x41, MCUSR = 0x54;
    const byte WDTIE = 0x40, WDCE = 0x10, WDE = 0x08, WDRF = 0x08;
    const int Wdt16Ms = 153_600;   // 2K cycles of the 128 kHz oscillator at 9.6 MHz

    static void Advance(AVR8Sharp.Core.Cpu cpu, int cycles)
    {
        cpu.Cycles += (ulong)cycles;
        cpu.Tick();
    }

    // The value of WDTCR once the window of a sequence, if any, has closed
    static byte Settled(AVR8Sharp.Core.Cpu cpu)
    {
        Advance(cpu, 6);
        return cpu.ReadData(WDTCR);
    }

    [Test(Description = "8.5.2 WDCE: \"To clear the WDE bit, and/or change the prescaler bits, WDCE must be set\"; 8.4: \"alterations to " +
                        "the Watchdog set-up must follow timed sequences. The sequence for clearing WDE and changing time-out configuration\"; " +
                        "Table 8-1 with WDTON unprogrammed: without the sequence WDE can be set but not cleared, WDP3:0 do not change, and " +
                        "WDTIE, which no sentence protects, is written freely")]
    public void WdtonUnprogrammed_WithoutTheSequence()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.Pc = 0x20;
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCR, WDE | 0x05);        // set WDE and ask for 64K cycles
        var setWde = Settled(cpu);
        cpu.WriteData(WDTCR, 0x00);              // clear WDE
        var clearWde = Settled(cpu);
        cpu.WriteData(WDTCR, WDTIE | WDE);
        var setWdtie = Settled(cpu);
        cpu.WriteData(WDTCR, WDE);
        var clearWdtie = Settled(cpu);
        cpu.WriteData(WDTCR, WDE | 0x20);        // WDP3
        var wdp3 = Settled(cpu);
        Assert.Multiple(() =>
        {
            Assert.That(setWde, Is.EqualTo(WDE), "WDE set; WDP2:0 kept at 000");
            Assert.That(clearWde, Is.EqualTo(WDE), "WDE not cleared");
            Assert.That(setWdtie, Is.EqualTo(WDTIE | WDE), "WDTIE set");
            Assert.That(clearWdtie, Is.EqualTo(WDE), "WDTIE cleared");
            Assert.That(wdp3, Is.EqualTo(WDE), "WDP3 kept at 0");
        });
    }

    [Test(Description = "8.4: \"1. In the same operation, write a logic one to the Watchdog change enable bit (WDCE) and WDE ... 2. Within " +
                        "the next four clock cycles, write the WDE and Watchdog prescaler bits (WDP) as desired, but with the WDCE bit " +
                        "cleared\": with WDTON unprogrammed the sequence clears WDE and changes WDP3:0, and the new time-out is Table 8-2's")]
    public void WdtonUnprogrammed_WithTheSequence()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.Pc = 0x20;
        cpu.WriteData(MCUSR, 0);
        cpu.WriteData(WDTCR, WDE);
        cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, 0x21);              // WDE cleared, WDP3:0 = 1001
        var cleared = Settled(cpu);
        cpu.WriteData(WDTCR, WDCE | WDE | 0x21);
        cpu.WriteData(WDTCR, WDE | 0x01);        // reset mode, WDP3:0 = 0001, 4K cycles
        var changed = Settled(cpu);
        cpu.WriteData(MCUSR, 0);
        // The count started with the WDE write above (the watchdog was stopped)
        Advance(cpu, 2 * Wdt16Ms - 20);
        var before = cpu.ReadData(MCUSR) & WDRF;
        Advance(cpu, 20);
        Assert.Multiple(() =>
        {
            Assert.That(cleared, Is.EqualTo(0x21), "WDE cleared and WDP3:0 = 1001");
            Assert.That(changed, Is.EqualTo(WDE | 0x01), "WDP3:0 = 0001");
            Assert.That(before, Is.Zero);
            Assert.That(cpu.ReadData(MCUSR) & WDRF, Is.EqualTo(WDRF), "reset after 4K oscillator cycles");
        });
    }

    [Test(Description = "8.4: \"The Watchdog always on (WDTON) fuse, if programmed, will force the Watchdog Timer to System Reset mode. " +
                        "With the fuse programmed the System Reset mode bit (WDE) and Interrupt mode bit (WDTIE) are locked to 1 and 0 " +
                        "respectively. To further ensure program security, alterations to the Watchdog set-up must follow timed sequences\": " +
                        "with WDTON programmed WDP3:0 change through the sequence only, and WDE and WDTIE never")]
    public void WdtonProgrammed_TheTimeOutChangesThroughTheSequenceOnly()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.Pc = 0x20;
        sim.SelfProgramming.LowFuse = 0x5A;     // the preset's 0x7A with WDTON (bit 5) programmed
        cpu.WriteData(MCUSR, 0);
        var atStart = cpu.ReadData(WDTCR);
        cpu.WriteData(WDTCR, 0x01);              // WDP 0001 and WDE cleared, without the sequence
        var direct = Settled(cpu);
        cpu.WriteData(WDTCR, WDTIE | WDE | 0x01);
        var wdtie = Settled(cpu);
        cpu.WriteData(WDTCR, WDCE | WDE);
        cpu.WriteData(WDTCR, WDTIE | 0x01);      // WDE cleared, WDTIE set, WDP 0001, within the window
        var sequence = Settled(cpu);
        Assert.Multiple(() =>
        {
            Assert.That(atStart, Is.EqualTo(WDE), "WDE locked to one");
            Assert.That(direct, Is.EqualTo(WDE), "neither WDE nor WDP changes without the sequence");
            Assert.That(wdtie, Is.EqualTo(WDE), "WDTIE locked to zero");
            Assert.That(sequence, Is.EqualTo(WDE | 0x01), "the sequence changes WDP only");
        });
    }
}
